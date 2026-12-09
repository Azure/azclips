#!/usr/bin/env python3
"""Offline process-tree lifetime checks using local Python children only."""

import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
from threading import Event, Thread
import time
from types import SimpleNamespace
import unittest
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import live_test_process as processes  # noqa: E402


class ProcessTreeTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()

    def run_tree(self, script, timeout=10):
        with (self.root / "output.log").open("wb") as output:
            return processes.run_process_tree([sys.executable, "-c", script],
                                              cwd=self.root, env=os.environ.copy(),
                                              stdout=output, timeout=timeout)

    def test_completed_command_preserves_exit_code_and_log_redirection(self):
        result = self.run_tree("print('local fixture'); raise SystemExit(7)")
        self.assertEqual(result.returncode, 7)
        self.assertEqual((self.root / "output.log").read_text().strip(), "local fixture")

    def assert_exited(self, pid):
        if os.name == "nt":
            import ctypes
            from ctypes import wintypes
            api = ctypes.WinDLL("kernel32", use_last_error=True)
            api.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
            api.OpenProcess.restype = wintypes.HANDLE
            api.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
            api.WaitForSingleObject.restype = wintypes.DWORD
            api.CloseHandle.argtypes = [wintypes.HANDLE]
            handle = api.OpenProcess(0x00100000, False, pid)  # SYNCHRONIZE only.
            if not handle:
                self.assertEqual(ctypes.get_last_error(), 87)  # Already reaped.
                return
            try:
                self.assertEqual(api.WaitForSingleObject(handle, 0), 0)
            finally:
                api.CloseHandle(handle)
        elif sys.platform == "linux":
            path = Path(f"/proc/{pid}/stat")
            if path.exists():
                self.assertIn(path.read_text().rsplit(") ", 1)[1].split()[0], {"Z", "X"})
        else:
            with self.assertRaises(ProcessLookupError):
                os.kill(pid, 0)

    def test_timeout_and_early_parent_exit_stop_child_and_grandchild_before_return(self):
        for early_exit in (False, True):
            with self.subTest(early_exit=early_exit):
                # The grandchild holds an output open and writes a heartbeat. The
                # parent waits for readiness, making both generations observable.
                grandchild = (
                    "import os; from pathlib import Path; from threading import Event; "
                    "Path('grandchild.pid').write_text(str(os.getpid())); "
                    "stream=open('heartbeat','ab',buffering=0); delay=Event(); "
                    "exec('while True:\\n stream.write(b\"x\"); delay.wait(0.01)')"
                )
                child = (
                    "import os,subprocess,sys; from pathlib import Path; from threading import Event; "
                    "Path('child.pid').write_text(str(os.getpid())); "
                    f"subprocess.Popen([sys.executable,'-c',{grandchild!r}]); Event().wait(120)"
                )
                parent = (
                    "import subprocess,sys,time; from pathlib import Path; from threading import Event; "
                    f"subprocess.Popen([sys.executable,'-c',{child!r}]); "
                    "deadline=time.monotonic()+8; "
                    "exec('while not Path(\"heartbeat\").exists():\\n "
                    "assert time.monotonic()<deadline; Event().wait(0.01)'); "
                    + ("sys.exit(0)" if early_exit else "Event().wait(120)")
                )
                for name in ("child.pid", "grandchild.pid", "heartbeat"):
                    (self.root / name).unlink(missing_ok=True)
                try:
                    if early_exit:
                        self.assertEqual(self.run_tree(parent).returncode, 0)
                    else:
                        with self.assertRaises(subprocess.TimeoutExpired):
                            self.run_tree(parent, timeout=3)
                    for name in ("child.pid", "grandchild.pid"):
                        self.assertTrue((self.root / name).exists(), "Local process fixture never became ready.")
                        self.assert_exited(int((self.root / name).read_text()))
                    heartbeat = self.root / "heartbeat"
                    before = heartbeat.read_bytes()
                    Event().wait(0.1)
                    self.assertEqual(heartbeat.read_bytes(), before)
                    # The next run can replace outputs immediately after return.
                    heartbeat.unlink()
                finally:
                    # A failing assertion must not leave the synthetic fixture running.
                    for name in ("grandchild.pid", "child.pid"):
                        path = self.root / name
                        if path.exists():
                            pid = int(path.read_text())
                            try:
                                if os.name == "nt":
                                    subprocess.run(["taskkill", "/F", "/T", "/PID", str(pid)],
                                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
                                else:
                                    os.kill(pid, 9)
                            except ProcessLookupError:
                                pass

    @unittest.skipUnless(os.name == "nt", "Windows containment contract")
    def test_assignment_failure_never_unblocks_launcher(self):
        with mock.patch.object(processes._WindowsJob, "assign", side_effect=OSError("synthetic failure")):
            with self.assertRaises(OSError):
                self.run_tree("from pathlib import Path; Path('must-not-run').touch()")
        self.assertFalse((self.root / "must-not-run").exists())

    @unittest.skipUnless(os.name == "nt", "Windows containment contract")
    def test_job_freeze_keeps_existing_members_but_blocks_new_descendants(self):
        job = processes._WindowsJob()
        child = "from threading import Event; Event().wait(120)"
        attempt = (
            "try:\n subprocess.Popen([sys.executable, '-c', 'pass'])\n"
            "except OSError:\n Path('new-process-blocked').touch()\n"
            "else:\n raise AssertionError('Job allowed a new descendant during teardown.')"
        )
        script = (
            "import subprocess,sys; from pathlib import Path; "
            "sys.stdin.buffer.read(1); "
            f"child=subprocess.Popen([sys.executable,'-c',{child!r}]); "
            "Path('child.pid').write_text(str(child.pid)); "
            "sys.stdin.buffer.read(1); "
            f"exec({attempt!r})"
        )
        with (self.root / "output.log").open("wb") as output:
            process = subprocess.Popen([sys.executable, "-I", "-S", "-c", script], cwd=self.root,
                                       stdin=subprocess.PIPE, stdout=output, stderr=subprocess.STDOUT)
            try:
                job.assign(process)
                process.stdin.write(b"1")
                process.stdin.flush()
                ready = self.root / "child.pid"
                deadline = time.monotonic() + 10
                while not ready.exists() and time.monotonic() < deadline:
                    Event().wait(0.01)
                self.assertTrue(ready.exists(), "Synthetic descendant did not become ready.")
                self.assertGreaterEqual(len(handles := job._member_handles()), 2)
                for handle in handles:
                    job.api.CloseHandle(handle)
                job._stop_new_processes()
                self.assertIsNone(process.poll(), "Freezing new creation terminated an existing member.")
                process.stdin.write(b"2")
                process.stdin.close()
                self.assertEqual(process.wait(timeout=10), 0)
                self.assertTrue((self.root / "new-process-blocked").exists())
            finally:
                job.terminate_and_wait()
                if process.poll() is None:
                    process.kill()
                process.wait()
                if not process.stdin.closed:
                    process.stdin.close()
                job.close()
        self.assert_exited(int((self.root / "child.pid").read_text()))

    def test_posix_starts_private_session_and_waits_for_group_after_root(self):
        process = mock.Mock(pid=314, wait=mock.Mock(return_value=0))
        posix = SimpleNamespace(name="posix", killpg=mock.Mock())
        with (mock.patch.object(processes.subprocess, "Popen", return_value=process) as popen,
              mock.patch.object(processes, "os", posix),
              mock.patch.object(processes.signal, "SIGKILL", 9, create=True),
              mock.patch.object(processes, "_posix_group_alive", side_effect=[True, False]) as alive):
            self.run_tree("pass")
        self.assertTrue(popen.call_args.kwargs["start_new_session"])
        self.assertFalse(popen.call_args.kwargs["shell"])
        self.assertEqual(posix.killpg.call_args_list, [mock.call(314, 9), mock.call(314, 9)])
        self.assertEqual(process.wait.call_count, 3)
        self.assertEqual(alive.call_count, 2)

    def test_posix_timeout_waits_for_descendants_before_propagating(self):
        timeout = subprocess.TimeoutExpired(["synthetic command"], 10)
        process = mock.Mock(pid=314, wait=mock.Mock(side_effect=[timeout, -9]))
        posix = SimpleNamespace(name="posix", killpg=mock.Mock())
        events = []

        def alive(group):
            events.append("descendants-stopped")
            self.assertEqual(process.wait.call_count, 2)
            return False

        with (mock.patch.object(processes.subprocess, "Popen", return_value=process),
              mock.patch.object(processes, "os", posix),
              mock.patch.object(processes.signal, "SIGKILL", 9, create=True),
              mock.patch.object(processes, "_posix_group_alive", side_effect=alive)):
            with self.assertRaises(subprocess.TimeoutExpired) as caught:
                self.run_tree("pass")
        self.assertIs(caught.exception, timeout)
        posix.killpg.assert_called_once_with(314, 9)
        self.assertEqual(events, ["descendants-stopped"])

    def test_posix_already_exited_group_is_still_reaped(self):
        process = mock.Mock(pid=314, wait=mock.Mock(return_value=0))
        posix = SimpleNamespace(name="posix", killpg=mock.Mock(side_effect=ProcessLookupError))
        with (mock.patch.object(processes.subprocess, "Popen", return_value=process),
              mock.patch.object(processes, "os", posix),
              mock.patch.object(processes.signal, "SIGKILL", 9, create=True),
              mock.patch.object(processes, "_posix_group_alive", return_value=False)):
            self.assertEqual(self.run_tree("pass").returncode, 0)
        self.assertEqual(process.wait.call_count, 2)

    def test_posix_cleanup_error_does_not_release_containment(self):
        process = mock.Mock(pid=314, wait=mock.Mock(return_value=0))
        posix = SimpleNamespace(name="posix", killpg=mock.Mock(side_effect=[PermissionError, None]))
        with (mock.patch.object(processes.subprocess, "Popen", return_value=process),
              mock.patch.object(processes, "os", posix),
              mock.patch.object(processes.signal, "SIGKILL", 9, create=True),
              mock.patch.object(processes, "_posix_group_alive", return_value=False) as alive):
            self.assertEqual(self.run_tree("pass").returncode, 0)
        self.assertEqual(posix.killpg.call_count, 2)
        alive.assert_called_once_with(314)

    def test_termination_during_launch_wait_or_teardown_stops_group_before_exit(self):
        # Exercise the POSIX control flow on either OS. Custom prior handlers keep
        # the unfixed implementation's signals safe while still exposing its bug.
        for phase in ("launch", "wait", "teardown"):
            with self.subTest(phase=phase):
                events = []
                previous = {sig: signal.signal(sig, lambda sig, frame: events.append("old-handler"))
                            for sig in (signal.SIGTERM, signal.SIGINT)}
                installed = {sig: signal.getsignal(sig) for sig in previous}
                process = mock.Mock(pid=314)

                def launch(*args, **kwargs):
                    events.append("launch")
                    if phase == "launch":
                        signal.raise_signal(signal.SIGTERM)
                    return process

                def wait(**kwargs):
                    events.append("wait")
                    if phase == "wait" and events.count("wait") == 1:
                        signal.raise_signal(signal.SIGTERM)
                    return 0

                def kill(group, sig):
                    events.append("terminate-group")
                    # Further cancellation during teardown must not interrupt
                    # the process wait or the group-quiescence barrier.
                    signal.raise_signal(signal.SIGTERM)
                    signal.raise_signal(signal.SIGINT)

                process.wait.side_effect = wait
                posix = SimpleNamespace(name="posix", killpg=kill)
                try:
                    with (mock.patch.object(processes.subprocess, "Popen", side_effect=launch),
                          mock.patch.object(processes, "os", posix),
                          mock.patch.object(processes.signal, "SIGKILL", 9, create=True),
                          mock.patch.object(processes, "_posix_group_alive",
                                            side_effect=lambda group: events.append("quiescent") or False)):
                        with self.assertRaises(SystemExit) as caught:
                            self.run_tree("pass")
                    self.assertEqual(caught.exception.code, 128 + signal.SIGTERM)
                    self.assertNotIn("old-handler", events)
                    self.assertEqual(events[-3:], ["terminate-group", "wait", "quiescent"])
                    for sig, handler in installed.items():
                        self.assertIs(signal.getsignal(sig), handler)
                finally:
                    for sig, handler in previous.items():
                        signal.signal(sig, handler)

    def test_signal_handlers_are_restored_after_completion_and_launch_failure(self):
        previous = signal.signal(signal.SIGTERM, signal.SIG_IGN)
        try:
            self.assertEqual(self.run_tree("pass").returncode, 0)
            self.assertEqual(signal.getsignal(signal.SIGTERM), signal.SIG_IGN)
            with mock.patch.object(processes.subprocess, "Popen", side_effect=OSError("synthetic launch failure")):
                with self.assertRaises(OSError):
                    self.run_tree("pass")
            self.assertEqual(signal.getsignal(signal.SIGTERM), signal.SIG_IGN)
        finally:
            signal.signal(signal.SIGTERM, previous)

    def test_partial_signal_install_failure_restores_handlers_without_launch(self):
        previous = {sig: signal.getsignal(sig) for sig in (signal.SIGTERM, signal.SIGINT)}
        install = signal.signal

        def partial(sig, handler):
            if sig == signal.SIGINT and getattr(handler, "__self__", None) is not None:
                raise OSError("synthetic signal setup failure")
            return install(sig, handler)

        with (mock.patch.object(processes.signal, "signal", side_effect=partial),
              mock.patch.object(processes.subprocess, "Popen") as popen):
            with self.assertRaises(OSError):
                self.run_tree("pass")
            popen.assert_not_called()
        for sig, handler in previous.items():
            self.assertIs(signal.getsignal(sig), handler)

    @unittest.skipUnless(os.name == "nt", "Windows containment and catchable signal contract")
    def test_windows_assignment_cancellation_is_deferred_through_job_teardown(self):
        events = []
        assign = processes._WindowsJob.assign
        teardown = processes._WindowsJob.terminate_and_wait

        def cancel_after_assignment(job, process):
            assign(job, process)
            signal.raise_signal(signal.SIGTERM)
            events.append("assigned")

        def finish(job):
            signal.raise_signal(signal.SIGTERM)
            signal.raise_signal(signal.SIGINT)
            teardown(job)
            events.append("stopped")

        with (mock.patch.object(processes._WindowsJob, "assign", cancel_after_assignment),
              mock.patch.object(processes._WindowsJob, "terminate_and_wait", finish)):
            with self.assertRaises(SystemExit) as caught:
                self.run_tree("from threading import Event; Event().wait(120)")
        self.assertEqual(caught.exception.code, 128 + signal.SIGTERM)
        self.assertEqual(events, ["assigned", "stopped"])

    def test_non_main_thread_is_rejected_before_launch(self):
        failures = []

        def run():
            try:
                self.run_tree("pass")
            except BaseException as error:
                failures.append(error)

        with mock.patch.object(processes.subprocess, "Popen") as popen:
            thread = Thread(target=run)
            thread.start()
            thread.join(timeout=10)
            self.assertFalse(thread.is_alive())
            popen.assert_not_called()
        self.assertEqual(len(failures), 1)
        self.assertIsInstance(failures[0], OSError)

    @unittest.skipUnless(os.name == "posix", "Native POSIX signals and checkout locking")
    def test_sigterm_keeps_checkout_locked_until_descendants_stop_despite_repeated_signals(self):
        import report_live_tests as reports

        grandchild = (
            "import os; from pathlib import Path; from threading import Event; "
            "Path('grandchild.pid').write_text(str(os.getpid())); "
            "stream=open('signal-heartbeat','ab',buffering=0); delay=Event(); "
            "exec('while True:\\n stream.write(b\"x\"); delay.wait(0.01)')"
        )
        child = (
            "import os,subprocess,sys; from pathlib import Path; from threading import Event; "
            "Path('group.pid').write_text(str(os.getpid())); "
            f"subprocess.Popen([sys.executable,'-c',{grandchild!r}]); Event().wait(120)"
        )
        fixture = (
            "import os,sys; from pathlib import Path; from threading import Event\n"
            f"sys.path.insert(0,{str(Path(processes.__file__).parent)!r})\n"
            "import live_test_process as processes\nimport report_live_tests as reports\n"
            "original=processes._posix_group_alive\n"
            "def barrier(group):\n"
            " if original(group): return True\n"
            " Path('teardown-ready').touch()\n"
            " while not Path('release-teardown').exists(): Event().wait(0.01)\n"
            " return False\n"
            "processes._posix_group_alive=barrier\n"
            "with reports.execution_lock(Path.cwd()), open('child-output.log','wb') as output:\n"
            f" processes.run_process_tree([sys.executable,'-c',{child!r}], cwd=Path.cwd(), "
            "env=os.environ.copy(), stdout=output, timeout=60)\n"
        )

        def ready(name):
            path = self.root / name
            deadline = time.monotonic() + 10
            while not path.exists() and runner.poll() is None and time.monotonic() < deadline:
                Event().wait(0.01)
            self.assertTrue(path.exists(), f"Synthetic signal fixture did not reach {name}.")
            return path

        with (self.root / "signal-runner.log").open("wb") as output:
            runner = subprocess.Popen([sys.executable, "-I", "-S", "-c", fixture], cwd=self.root,
                                      stdout=output, stderr=subprocess.STDOUT)
            try:
                heartbeat = ready("signal-heartbeat")
                os.kill(runner.pid, signal.SIGTERM)
                ready("teardown-ready")
                for name in ("group.pid", "grandchild.pid"):
                    self.assert_exited(int((self.root / name).read_text()))
                before = heartbeat.read_bytes()
                for sig in (signal.SIGTERM, signal.SIGINT, signal.SIGHUP, signal.SIGQUIT):
                    os.kill(runner.pid, sig)
                Event().wait(0.1)
                self.assertIsNone(runner.poll(), "Catchable signal bypassed the teardown barrier.")
                with self.assertRaises(OSError):
                    with reports.execution_lock(self.root):
                        self.fail("Checkout lock released before teardown completed.")
                self.assertEqual(heartbeat.read_bytes(), before)
                (self.root / "release-teardown").touch()
                self.assertEqual(runner.wait(timeout=10), 128 + signal.SIGTERM)
                with reports.execution_lock(self.root):
                    self.assertEqual(heartbeat.read_bytes(), before)
            finally:
                (self.root / "release-teardown").touch()
                group = self.root / "group.pid"
                if group.exists():
                    try:
                        os.killpg(int(group.read_text()), signal.SIGKILL)
                    except ProcessLookupError:
                        pass
                if runner.poll() is None:
                    runner.kill()
                runner.wait(timeout=10)

    def test_linux_quiescence_distinguishes_active_zombie_and_other_groups(self):
        # /proc stat fields after the final ')' are state, parent PID, group PID.
        # Process names themselves may contain ')' and spaces.
        for state, group, expected in (("S", 314, True), ("Z", 314, False),
                                       ("X", 314, False), ("S", 999, False)):
            with self.subTest(state=state, group=group):
                path = mock.Mock()
                path.read_text.return_value = f"42 (name ) with spaces) {state} 1 {group} 0"
                with (mock.patch.object(processes.sys, "platform", "linux"),
                      mock.patch.object(processes.Path, "glob", return_value=[path])):
                    self.assertEqual(processes._posix_group_alive(314), expected)

    def test_linux_quiescence_tolerates_process_exiting_during_scan(self):
        path = mock.Mock()
        path.read_text.side_effect = FileNotFoundError
        with (mock.patch.object(processes.sys, "platform", "linux"),
              mock.patch.object(processes.Path, "glob", return_value=[path])):
            self.assertFalse(processes._posix_group_alive(314))

    @unittest.skipUnless(os.name == "nt", "Windows containment contract")
    def test_job_cleanup_waits_through_unconfirmed_accounting(self):
        job = processes._WindowsJob()
        api = job.api
        calls = []

        def query(handle, info_class, pointer, size, returned):
            calls.append("query")
            if len(calls) == 1:
                return False
            pointer._obj.active = 1 if len(calls) == 2 else 0
            return True

        try:
            with (mock.patch.object(job, "_stop_new_processes"),
                  mock.patch.object(job, "_member_handles", return_value=[]),
                  mock.patch.object(job, "api", SimpleNamespace(
                    TerminateJobObject=mock.Mock(return_value=False), QueryInformationJobObject=query))):
                job.terminate_and_wait()
            self.assertEqual(calls, ["query", "query", "query"])
        finally:
            job.api = api
            job.close()

    @unittest.skipUnless(os.name == "nt", "Windows containment contract")
    def test_job_waits_for_each_process_signal_not_just_zero_accounting(self):
        job = processes._WindowsJob()
        events = []
        # Job accounting would report zero immediately. The first descendant is
        # not signalled yet: teardown must retry the handle wait before returning.
        waits = iter((258, 0, 0, 0))

        def wait(handle, timeout):
            result = next(waits)
            events.append(("wait", handle, result))
            return result

        def query(handle, info_class, pointer, size, returned):
            pointer._obj.active = 0
            events.append(("accounting-zero",))
            return True

        try:
            with (mock.patch.object(job, "_stop_new_processes", side_effect=lambda: events.append(("freeze",))),
                  mock.patch.object(job, "_member_handles", side_effect=lambda: events.append(("snapshot",)) or [101, 102]),
                  mock.patch.object(job, "api", SimpleNamespace(
                      TerminateJobObject=mock.Mock(return_value=True),
                      WaitForSingleObject=wait, QueryInformationJobObject=query,
                      CloseHandle=lambda handle: events.append(("close", handle))))):
                job.terminate_and_wait()
            self.assertEqual(events, [
                ("freeze",), ("snapshot",),
                ("wait", 101, 258), ("wait", 102, 0),
                ("wait", 101, 0), ("wait", 102, 0),
                ("close", 101), ("close", 102), ("accounting-zero",),
            ])
        finally:
            job.close()

    @unittest.skipUnless(os.name == "nt", "Windows containment contract")
    def test_job_retries_unconfirmed_handle_snapshot_before_termination(self):
        job = processes._WindowsJob()
        events = []
        snapshots = iter((OSError("synthetic snapshot failure"), [101]))

        def snapshot():
            events.append("snapshot")
            value = next(snapshots)
            if isinstance(value, OSError):
                raise value
            return value

        def query(handle, info_class, pointer, size, returned):
            pointer._obj.active = 0
            return True

        try:
            with (mock.patch.object(job, "_stop_new_processes", side_effect=lambda: events.append("freeze")),
                  mock.patch.object(job, "_member_handles", side_effect=snapshot),
                  mock.patch.object(job, "api", SimpleNamespace(
                      TerminateJobObject=lambda handle, code: events.append("terminate") or True,
                      WaitForSingleObject=lambda handle, timeout: 0,
                      QueryInformationJobObject=query, CloseHandle=lambda handle: None))):
                job.terminate_and_wait()
            self.assertEqual(events[:5], ["freeze", "snapshot", "freeze", "snapshot", "terminate"])
        finally:
            job.close()

    @unittest.skipUnless(os.name == "nt", "Windows containment contract")
    def test_job_member_snapshot_grows_buffer_and_rejects_reused_pids(self):
        job = processes._WindowsJob()
        queries = []
        closed = []

        def query(handle, info_class, pointer, size, returned):
            self.assertEqual(info_class, 3)
            members = pointer._obj
            capacity = len(members.pids)
            queries.append(capacity)
            members.assigned = 20
            members.count = min(20, capacity)
            for index in range(members.count):
                members.pids[index] = index + 1
            return True

        def contained(handle, job_handle, pointer):
            # PID 1 has been reused by an unrelated process; do not retain its handle.
            pointer._obj.value = handle != 101
            return True

        try:
            with mock.patch.object(job, "api", SimpleNamespace(
                    QueryInformationJobObject=query,
                    OpenProcess=lambda access, inherit, pid: pid + 100,
                    IsProcessInJob=contained, CloseHandle=closed.append)):
                handles = job._member_handles()
            self.assertEqual(queries, [16, 32])
            self.assertEqual(handles, list(range(102, 121)))
            self.assertEqual(closed, [101])
        finally:
            job.close()


if __name__ == "__main__":
    unittest.main()
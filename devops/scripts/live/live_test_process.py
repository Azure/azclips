"""Contain a test invocation and wait for its descendants before returning.

Windows uses a Job Object; POSIX uses a private session/process group. Neither
path returns on timeout until the contained processes can no longer write files.
"""

from __future__ import annotations

import os
from pathlib import Path
import signal
import subprocess
import sys
from threading import Event, current_thread, main_thread
from typing import BinaryIO


class _TerminationSignals:
    """Defer cancellation while launching or tearing down; unwind only at wait."""

    def __init__(self):
        self.requested: int | None = None
        self.waiting = False
        self.previous = {}

    def _handle(self, signum, frame):
        if self.requested is None:
            self.requested = signum
        if self.waiting:
            # Further catchable cancellation must not interrupt the finally blocks
            # that contain and reap descendants after this first request.
            self.waiting = False
            raise SystemExit(128 + self.requested)

    def __enter__(self):
        if current_thread() is not main_thread():
            raise OSError("Process-tree execution requires the main thread.")
        try:
            for name in ("SIGTERM", "SIGINT", "SIGHUP", "SIGQUIT", "SIGBREAK"):
                signum = getattr(signal, name, None)
                if signum is not None and signum not in self.previous:
                    self.previous[signum] = signal.signal(signum, self._handle)
        except BaseException:
            self.__exit__(*sys.exc_info())
            raise
        return self

    def wait(self, process, timeout):
        try:
            self.waiting = True
            if self.requested is not None:
                self._handle(self.requested, None)
            return process.wait(timeout=timeout)
        finally:
            self.waiting = False

    def __exit__(self, kind, value, traceback):
        for signum, handler in self.previous.items():
            signal.signal(signum, handler)
        if self.requested is not None:
            raise SystemExit(128 + self.requested)


def _posix_group_alive(group: int) -> bool:
    if sys.platform == "linux":
        # Orphaned zombies may outlive their reaper in containers. They cannot run
        # or write; waiting for their removal would unnecessarily retain the lock.
        for path in Path("/proc").glob("[0-9]*/stat"):
            try:
                fields = path.read_text().rsplit(") ", 1)[1].split()
                if int(fields[2]) == group and fields[0] not in {"Z", "X"}:
                    return True
            except (FileNotFoundError, ProcessLookupError):
                continue
        return False
    try:
        os.killpg(group, 0)
    except ProcessLookupError:
        return False
    return True


class _WindowsJob:
    """Assign a gated launcher before it can create any test descendants."""

    def __init__(self):
        import ctypes
        from ctypes import wintypes

        class BasicLimits(ctypes.Structure):
            _fields_ = [
                ("process_time", ctypes.c_longlong), ("job_time", ctypes.c_longlong),
                ("flags", wintypes.DWORD), ("min_working_set", ctypes.c_size_t),
                ("max_working_set", ctypes.c_size_t), ("active_limit", wintypes.DWORD),
                ("affinity", ctypes.c_size_t), ("priority", wintypes.DWORD),
                ("scheduling", wintypes.DWORD),
            ]

        class ExtendedLimits(ctypes.Structure):
            _fields_ = [("basic", BasicLimits), ("io", ctypes.c_ulonglong * 6),
                        ("process_memory", ctypes.c_size_t), ("job_memory", ctypes.c_size_t),
                        ("peak_process_memory", ctypes.c_size_t), ("peak_job_memory", ctypes.c_size_t)]

        class Accounting(ctypes.Structure):
            _fields_ = [("times", ctypes.c_longlong * 4), ("page_faults", wintypes.DWORD),
                        ("total", wintypes.DWORD), ("active", wintypes.DWORD),
                        ("terminated", wintypes.DWORD)]

        self.ctypes = ctypes
        self.accounting_type = Accounting
        self.limits_type = ExtendedLimits
        self.api = ctypes.WinDLL("kernel32", use_last_error=True)
        signatures = {
            "CreateJobObjectW": ([ctypes.c_void_p, wintypes.LPCWSTR], wintypes.HANDLE),
            "SetInformationJobObject": ([wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD], wintypes.BOOL),
            "QueryInformationJobObject": ([wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p], wintypes.BOOL),
            "AssignProcessToJobObject": ([wintypes.HANDLE, wintypes.HANDLE], wintypes.BOOL),
            "TerminateJobObject": ([wintypes.HANDLE, wintypes.UINT], wintypes.BOOL),
            "OpenProcess": ([wintypes.DWORD, wintypes.BOOL, wintypes.DWORD], wintypes.HANDLE),
            "IsProcessInJob": ([wintypes.HANDLE, wintypes.HANDLE, ctypes.POINTER(wintypes.BOOL)], wintypes.BOOL),
            "WaitForSingleObject": ([wintypes.HANDLE, wintypes.DWORD], wintypes.DWORD),
            "CloseHandle": ([wintypes.HANDLE], wintypes.BOOL),
        }
        for name, (arguments, result) in signatures.items():
            function = getattr(self.api, name)
            function.argtypes, function.restype = arguments, result
        self.handle = self.api.CreateJobObjectW(None, None)
        if not self.handle:
            raise ctypes.WinError(ctypes.get_last_error())
        limits = ExtendedLimits()
        limits.basic.flags = 0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE; no breakaway.
        if not self.api.SetInformationJobObject(self.handle, 9, ctypes.byref(limits), ctypes.sizeof(limits)):
            error = ctypes.WinError(ctypes.get_last_error())
            self.close()
            raise error

    def assign(self, process: subprocess.Popen) -> None:
        # PROCESS_TERMINATE | PROCESS_SET_QUOTA; no credential/profile access.
        handle = self.api.OpenProcess(0x0001 | 0x0100, False, process.pid)
        if not handle:
            raise self.ctypes.WinError(self.ctypes.get_last_error())
        try:
            if not self.api.AssignProcessToJobObject(self.handle, handle):
                raise self.ctypes.WinError(self.ctypes.get_last_error())
        finally:
            self.api.CloseHandle(handle)

    def _stop_new_processes(self) -> None:
        # With a limit of one, no existing member can add another process to this
        # job. Existing members are not evicted. This closes the enumeration/spawn
        # race before retaining handles for the final termination barrier.
        limits = self.limits_type()
        limits.basic.flags = 0x2000 | 0x0008  # KILL_ON_JOB_CLOSE | ACTIVE_PROCESS.
        limits.basic.active_limit = 1
        if not self.api.SetInformationJobObject(
                self.handle, 9, self.ctypes.byref(limits), self.ctypes.sizeof(limits)):
            raise self.ctypes.WinError(self.ctypes.get_last_error())

    def _member_handles(self) -> list[int]:
        """Retain waitable handles, not reusable PIDs, before starting termination."""
        from ctypes import wintypes

        capacity = 16
        while True:
            class Members(self.ctypes.Structure):
                _fields_ = [("assigned", wintypes.DWORD), ("count", wintypes.DWORD),
                            ("pids", self.ctypes.c_size_t * capacity)]

            members = Members()
            if self.api.QueryInformationJobObject(
                    self.handle, 3, self.ctypes.byref(members), self.ctypes.sizeof(members), None):
                if members.count == members.assigned:
                    break
            elif self.ctypes.get_last_error() != 234:  # ERROR_MORE_DATA: grow buffer.
                raise self.ctypes.WinError(self.ctypes.get_last_error())
            capacity = max(capacity * 2, members.assigned)

        handles = []
        try:
            for pid in members.pids[:members.count]:
                # SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, never all access.
                handle = self.api.OpenProcess(0x00100000 | 0x1000, False, pid)
                if not handle:
                    error = self.ctypes.get_last_error()
                    if error == 87:  # Process naturally exited before OpenProcess.
                        continue
                    raise self.ctypes.WinError(error)
                handles.append(handle)
                contained = wintypes.BOOL()
                if not self.api.IsProcessInJob(handle, self.handle, self.ctypes.byref(contained)):
                    raise self.ctypes.WinError(self.ctypes.get_last_error())
                if not contained.value:
                    # The PID was reused outside this job. Never wait on or terminate
                    # that unrelated process, and retain all genuine member handles.
                    handles.pop()
                    self.api.CloseHandle(handle)
            return handles
        except BaseException:
            for handle in handles:
                self.api.CloseHandle(handle)
            raise

    def terminate_and_wait(self) -> None:
        delay = Event()
        while True:
            try:
                self._stop_new_processes()
                handles = self._member_handles()
                break
            except OSError:
                # Fail closed: do not release the checkout lock on an unverified
                # snapshot or process-creation restriction.
                delay.wait(0.01)
        try:
            while True:
                self.api.TerminateJobObject(self.handle, 1)
                # ActiveProcesses can reach zero before terminated process objects
                # are signalled. Their handles are the I/O-completion barrier.
                stopped = [self.api.WaitForSingleObject(handle, 10) == 0 for handle in handles]
                if all(stopped):
                    break
                delay.wait(0.01)
        finally:
            for handle in handles:
                self.api.CloseHandle(handle)
        while True:
            # Do not unwind to recording checks on an OS cleanup failure. Retain
            # containment and the checkout lock until accounting also confirms zero.
            self.api.TerminateJobObject(self.handle, 1)
            accounting = self.accounting_type()
            queried = self.api.QueryInformationJobObject(
                self.handle, 1, self.ctypes.byref(accounting), self.ctypes.sizeof(accounting), None)
            if queried and accounting.active == 0:
                return
            delay.wait(0.01)

    def close(self) -> None:
        self.api.CloseHandle(self.handle)


def run_process_tree(command: list[str], *, cwd: Path, env: dict[str, str],
                     stdout: BinaryIO, timeout: float) -> subprocess.CompletedProcess:
    """Wait for a command, then stop and await any descendants, even on failure.

    The deadline bounds test execution, not OS teardown: integrity checks and
    checkout-lock release must not race still-running descendants. Cleanup also
    runs if the launcher exits early, rather than relying on a live parent PID.
    """
    # Install before allocating containment or spawning anything. Recording a
    # signal (rather than raising) during launch closes the Popen/assignment race
    # without inheriting blocked signals or SIG_IGN into test descendants.
    with _TerminationSignals() as termination:
        return _run_process_tree(command, cwd=cwd, env=env, stdout=stdout,
                                 timeout=timeout, termination=termination)


def _run_process_tree(command, *, cwd, env, stdout, timeout, termination):
    if os.name == "nt":
        job = _WindowsJob()
        process = None
        try:
            # The launcher cannot create dotnet until assignment succeeds. Simply
            # assigning a running dotnet process would leave a child-creation race.
            gate = ("import subprocess,sys; "
                    "sys.stdin.buffer.read(1) == b'1' or sys.exit(125); "
                    "sys.exit(subprocess.call(sys.argv[1:], stdin=subprocess.DEVNULL))")
            process = subprocess.Popen([sys.executable, "-I", "-S", "-c", gate, *command], cwd=cwd,
                                       env=env, stdin=subprocess.PIPE, stdout=stdout,
                                       stderr=subprocess.STDOUT, shell=False)
            try:
                job.assign(process)
                process.stdin.write(b"1")
                process.stdin.close()
                return subprocess.CompletedProcess(command, termination.wait(process, timeout))
            finally:
                # The job waits for all members, not just the launcher. Keep the
                # log open and checkout lock held until ActiveProcesses reaches 0.
                try:
                    job.terminate_and_wait()
                finally:
                    if process.poll() is None:
                        process.kill()
                    process.wait()
                    if not process.stdin.closed:
                        process.stdin.close()
        finally:
            job.close()

    process = subprocess.Popen(command, cwd=cwd, env=env, stdout=stdout,
                               stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                               shell=False, start_new_session=True)
    try:
        return subprocess.CompletedProcess(command, termination.wait(process, timeout))
    finally:
        # The group survives its original leader, so this still reaches descendants
        # when dotnet exits before its test hosts or ignores their lifetime.
        delay = Event()
        while True:
            try:
                os.killpg(process.pid, signal.SIGKILL)
                process.wait()
                if not _posix_group_alive(process.pid):
                    break
            except ProcessLookupError:
                process.wait()
                break
            except OSError:
                # Failing to signal or inspect a group is not proof of teardown.
                # Keep the caller's lock instead of permitting an overlapping run.
                pass
            delay.wait(0.01)
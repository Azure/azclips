import assert from "node:assert/strict";
import { mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { runAzureCli, runLiveDemo, runProcess, withDeploymentParameters } from "./demo-live.mjs";

function fixture(t, failure) {
  const root = mkdtempSync(join(tmpdir(), "azclips-live-demo space-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const subscriptionId = "00000000-0000-0000-0000-000000000000";
  const group = "scenario-vm-bicep-demo-0123456789ab";
  const options = { authorized: true, subscriptionId, group, repo: root, bindingsDirectory: root,
    reportPath: join(root, "live-0123456789ab.json") };
  const events = [], messages = [], token = "synthetic-access-token-not-real";
  let present = failure === "preexisting", password, clock = 0, parameterUrl;
  const deps = {
    log: (message) => messages.push(message),
    now: () => clock,
    sleep: async () => { clock += 900_001; },
    plan: async (request) => {
      events.push("plan");
      password = request.password;
      assert.equal(request.accessToken, token);
      if (failure === "export") throw new Error(`export rejected ${password} ${token}`);
      return { plannedResourceCount: 5, planningForwardedMutations: 0, imageMetadataReads: 2,
        command: ["vm", "create", "--admin-password", "<in-memory>"], capture: { marker: "current-customization" } };
    },
    compile: async (capture, bindings) => {
      events.push("compile");
      assert.equal(capture.marker, "current-customization");
      assert.equal(bindings, root);
      if (failure === "compile") throw new Error("compiler rejected input");
      return { source: failure === "secret-template" ? password : "@secure()\nparam osProfile object\n",
        template: { parameters: { vm_properties_osProfile: { type: "secureObject" } }, resources: {} },
        parameters: { vm_properties_osProfile: { value: { adminPassword: password } } },
        edges: [{ from: "vm", to: "nic" }], templateSha256: "synthetic-template-hash" };
    },
    azure: async (args, timeout) => {
      const command = args.slice(0, args[0] === "deployment" ? 3 : 2).join(" ");
      events.push(command);
      assert.ok(args.includes(subscriptionId));
      const at = (flag) => args[args.indexOf(flag) + 1];
      switch (command) {
        case "account get-access-token":
          return { accessToken: token, subscription: subscriptionId, tenant: subscriptionId, expires_on: 9_999_999_999 };
        case "group exists": return present;
        case "group create":
          assert.ok(readFileSync(at("--name") === group ? options.reportPath.replace(".json", ".arm.json") : "", "utf8"));
          present = true;
          if (failure === "create") throw new Error("ambiguous create failure");
          return {};
        case "deployment group create": {
          assert.equal(timeout, 30 * 60_000);
          parameterUrl = at("--parameters");
          assert.equal(new URL(parameterUrl).hostname, "127.0.0.1");
          const response = await fetch(parameterUrl);
          assert.equal(response.headers.get("cache-control"), "no-store");
          const data = await response.json();
          assert.equal(data.parameters.vm_properties_osProfile.value.adminPassword, password);
          if (failure === "deployment" || failure === "both") throw new Error(`deployment failed with ${password} ${token}`);
          return { properties: { provisioningState: "Succeeded" } };
        }
        case "vm show":
          assert.ok(args.includes("--show-details"));
          if (failure === "readback") throw new Error("VM readback failed");
          return { id: `/subscriptions/${subscriptionId}/resourceGroups/${group}/providers/Microsoft.Compute/virtualMachines/scenario-vm`,
            provisioningState: "Succeeded", name: "scenario-vm", ...(failure === "secret-response" ? { accidental: password } : {}) };
        case "group show": return failure === "ownership" ? "another-run" : "0123456789ab";
        case "group delete":
          assert.ok(args.includes("--yes") && args.includes("--no-wait"));
          assert.ok(timeout > 0 && timeout <= 15 * 60_000);
          if (failure === "cleanup" || failure === "both") throw new Error("cleanup failed");
          if (failure !== "timeout") present = false;
          return null;
        default: throw new Error(`Unexpected Azure command: ${command}`);
      }
    },
  };
  return { root, options, deps, events, messages, token, password: () => password,
    parameterUrl: () => parameterUrl, report: () => JSON.parse(readFileSync(options.reportPath, "utf8")) };
}

test("exports actual inputs before Azure CLI deployment, reads the VM before verified deletion, and saves no secrets", async (t) => {
  const f = fixture(t);
  const result = await runLiveDemo(f.options, f.deps);
  assert.equal(result.status, "Passed");
  assert.equal(result.cleanup, "confirmed-absent");
  assert.equal(result.deploymentCommandInvocations, 1);
  const ordered = ["plan", "compile", "group create", "deployment group create", "vm show", "group delete"];
  for (let i = 1; i < ordered.length; i++) assert.ok(f.events.indexOf(ordered[i]) > f.events.indexOf(ordered[i - 1]));
  assert.ok(f.messages.findIndex((value) => value.startsWith("VM RESPONSE")) <
    f.messages.findIndex((value) => value.startsWith("CLEANUP")));
  assert.deepEqual(readdirSync(f.root).sort(), ["live-0123456789ab.arm.json", "live-0123456789ab.bicep", "live-0123456789ab.json"]);
  const saved = readdirSync(f.root).map((name) => readFileSync(join(f.root, name), "utf8")).join("") + f.messages.join("");
  assert.ok(!saved.includes(f.password()) && !saved.includes(f.token));
  await assert.rejects(fetch(f.parameterUrl()));
});

test("export, compiler, sensitive-template and pre-existing-group failures never create or delete Azure resources", async (t) => {
  for (const failure of ["export", "compile", "secret-template", "preexisting"]) {
    const f = fixture(t, failure);
    await assert.rejects(runLiveDemo(f.options, f.deps));
    assert.ok(!f.events.includes("group create") && !f.events.includes("group delete"));
    assert.equal(f.report().status, "Failed");
    assert.equal(f.report().cleanup, "not-needed");
    assert.ok(!readFileSync(f.options.reportPath, "utf8").includes(f.password()));
  }
});

test("ambiguous creation, deployment, VM readback and sensitive-response failures still clean up", async (t) => {
  for (const failure of ["create", "deployment", "readback", "secret-response"]) {
    const f = fixture(t, failure);
    await assert.rejects(runLiveDemo(f.options, f.deps));
    assert.ok(f.events.includes("group delete"));
    assert.equal(f.report().status, "Failed");
    assert.equal(f.report().cleanup, "confirmed-absent");
    const saved = readFileSync(f.options.reportPath, "utf8") + f.messages.join("");
    assert.ok(!saved.includes(f.password()) && !saved.includes(f.token));
    if (f.parameterUrl()) await assert.rejects(fetch(f.parameterUrl()));
  }
});

test("cleanup errors, ownership mismatches and timeouts cannot produce a successful report", async (t) => {
  for (const failure of ["cleanup", "ownership", "timeout", "both"]) {
    const f = fixture(t, failure);
    await assert.rejects(runLiveDemo(f.options, f.deps));
    const report = f.report();
    assert.equal(report.status, "Failed");
    assert.equal(report.cleanup, "failed");
    assert.ok(report.cleanupError);
    if (failure === "ownership") assert.ok(!f.events.includes("group delete"));
    if (failure === "both") assert.match(report.error, /deployment failed/);
    assert.ok(!JSON.stringify(report).includes(f.password()));
  }
});

test("live authorization is required before invoking any external command", async (t) => {
  const f = fixture(t);
  await assert.rejects(runLiveDemo({ ...f.options, authorized: false }, f.deps), /requires explicit/);
  assert.deepEqual(f.events, []);
});

test("interruption stops execution but does not cancel the independent cleanup", async (t) => {
  const f = fixture(t);
  const interruption = new AbortController();
  const azure = f.deps.azure;
  f.deps.azure = async (...args) => {
    const result = await azure(...args);
    if (args[0][0] === "deployment") interruption.abort(new Error("demo interrupted"));
    return result;
  };
  await assert.rejects(runLiveDemo({ ...f.options, signal: interruption.signal }, f.deps), /demo interrupted/);
  assert.ok(!f.events.includes("vm show"));
  assert.ok(f.events.includes("group delete"));
  assert.equal(f.report().cleanup, "confirmed-absent");
  assert.equal(f.report().status, "Failed");
});

test("the parameter endpoint rejects other routes/methods and serves the real values only once", async () => {
  let address;
  await withDeploymentParameters({ secure: { value: "synthetic-only" } }, async (url) => {
    address = url;
    assert.equal((await fetch(new URL("/wrong", url))).status, 404);
    assert.equal((await fetch(url, { method: "POST" })).status, 404);
    const response = await fetch(url);
    assert.equal(response.headers.get("cache-control"), "no-store");
    assert.deepEqual(await response.json(), { parameters: { secure: { value: "synthetic-only" } } });
    assert.equal((await fetch(url)).status, 404);
  });
  await assert.rejects(fetch(address));
  await assert.rejects(withDeploymentParameters({}, async () => {}), /did not retrieve/);
});

test("child processes are bounded and nonzero exits propagate", async () => {
  await assert.rejects(runProcess(process.execPath, ["-e", "setInterval(() => {}, 1000)"], { timeout: 500 }), /timed out/);
  await assert.rejects(runProcess(process.execPath, ["-e", "console.error('specific failure'); process.exit(3)"]),
    /failed \(3\): specific failure/);
  await assert.rejects(runProcess(process.execPath, ["-e", "console.log('compiler diagnostic'); process.exit(1)"],
    { includeStdoutOnError: true }), /compiler diagnostic/);
  await assert.rejects(runProcess(process.execPath, ["-e", "console.log('sensitive partial result'); process.exit(1)"]),
    (error) => !error.message.includes("sensitive partial result"));
  const interruption = new AbortController();
  const child = runProcess(process.execPath, ["-e", "setInterval(() => {}, 1000)"], { signal: interruption.signal });
  interruption.abort(new Error("owned child interrupted"));
  await assert.rejects(child, /owned child interrupted/);
});

test("the Windows CLI bridge preserves argument boundaries and supports empty delete output", { skip: process.platform !== "win32" }, async (t) => {
  const root = mkdtempSync(join(tmpdir(), "azclips-cli-bridge space-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const oldPath = process.env.PATH;
  t.after(() => { process.env.PATH = oldPath; });
  writeFileSync(join(root, "arguments.mjs"), "console.log(JSON.stringify(process.argv.slice(2)))");
  writeFileSync(join(root, "az.cmd"), `@echo off\r\nif "%1 %2"=="group delete" exit /b 0\r\n"${process.execPath}" "${join(root, "arguments.mjs")}" %*\r\n`);
  process.env.PATH = `${root};${oldPath}`;
  const args = ["deployment", "group", "create", "--template-file", join(root, "a & b's \u4e2d\u6587 template.arm.json"),
    "--parameters", "http://127.0.0.1:12345/random.json"];
  assert.deepEqual(await runAzureCli(args), args);
  assert.equal(await runAzureCli(["group", "delete"]), null);
});

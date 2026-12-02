import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { mkdirSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { setTimeout as sleep } from "node:timers/promises";
import { compileCapturedPlan } from "../../toolkit/tools/typespec-bicep/vm-live-compose.mjs";

const directory = dirname(fileURLToPath(import.meta.url));

export function runProcess(executable, args, { input = "", timeout = 300_000, cwd, env, signal, includeStdoutOnError = false } = {}) {
  return new Promise((accept, reject) => {
    signal?.throwIfAborted();
    const child = spawn(executable, args, { cwd, env, windowsHide: true, stdio: ["pipe", "pipe", "pipe"] });
    const stdout = [], stderr = [];
    let failure, size = 0;
    const stop = (error) => {
      if (failure) return;
      failure = error;
      if (child.pid && process.platform === "win32") {
        const killed = spawnSync("taskkill.exe", ["/PID", String(child.pid), "/T", "/F"],
          { windowsHide: true, encoding: "utf8", timeout: 10_000 });
        if (killed.error || killed.status !== 0)
          failure = new Error(`${error.message}; failed to stop owned process tree ${child.pid}`);
      } else child.kill("SIGKILL");
    };
    const timer = setTimeout(() => stop(new Error(`${executable} timed out after ${timeout} ms`)), timeout);
    const abort = () => stop(signal.reason);
    signal?.addEventListener("abort", abort, { once: true });
    for (const [stream, chunks] of [[child.stdout, stdout], [child.stderr, stderr]]) {
      stream.on("data", (chunk) => {
        size += chunk.length;
        if (size > 32 * 1024 * 1024) stop(new Error(`${executable} exceeded the output limit`));
        else chunks.push(chunk);
      });
    }
    child.on("error", (error) => {
      clearTimeout(timer);
      signal?.removeEventListener("abort", abort);
      reject(error);
    });
    child.stdin.on("error", (error) => { if (error.code !== "EPIPE") stop(error); });
    child.on("close", (code) => {
      clearTimeout(timer);
      signal?.removeEventListener("abort", abort);
      if (failure) reject(failure);
      else if (code !== 0) reject(new Error(`${executable} failed (${code}): ${Buffer.concat(stderr).toString("utf8")}` +
        (includeStdoutOnError ? Buffer.concat(stdout).toString("utf8") : "")));
      else accept(Buffer.concat(stdout).toString("utf8"));
    });
    child.stdin.end(input);
  });
}

function parseJson(text, operation) {
  try { return JSON.parse(text.replace(/^\uFEFF/, "")); }
  catch (error) {
    if (!(error instanceof SyntaxError)) throw error;
    throw new Error(`${operation} did not return valid JSON`);
  }
}

export async function runAzureCli(args, timeout = 300_000, signal) {
  const bypass = ["127.0.0.1", "localhost", process.env.NO_PROXY, process.env.no_proxy].filter(Boolean).join(",");
  const env = { ...process.env, NO_PROXY: bypass, no_proxy: bypass };
  let text;
  if (process.platform === "win32") {
    const script = `$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
$arguments = @([Console]::In.ReadToEnd() | ConvertFrom-Json)
& az @arguments
exit $LASTEXITCODE`;
    text = await runProcess("powershell.exe",
      ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", Buffer.from(script, "utf16le").toString("base64")],
      { input: JSON.stringify(args), timeout, env, signal });
  } else text = await runProcess("az", args, { timeout, env, signal });
  if (!text.trim() && args[0] === "group" && args[1] === "delete") return null;
  return parseJson(text, "Azure CLI");
}

export async function withDeploymentParameters(parameters, action) {
  const route = `/${randomBytes(32).toString("hex")}.json`;
  const body = JSON.stringify({ parameters });
  let consumed = false, host;
  const server = createServer((request, response) => {
    if (consumed || request.method !== "GET" || request.url !== route || request.headers.host !== host) {
      response.writeHead(404, { "Cache-Control": "no-store", Connection: "close" }).end();
      return;
    }
    consumed = true;
    response.writeHead(200, {
      "Content-Type": "application/json", "Content-Length": Buffer.byteLength(body),
      "Cache-Control": "no-store", Connection: "close",
    }).end(body);
  });
  server.requestTimeout = 10_000;
  server.headersTimeout = 10_000;
  await new Promise((accept, reject) => {
    server.once("error", reject);
    server.listen(0, "127.0.0.1", accept);
  });
  host = `127.0.0.1:${server.address().port}`;
  try {
    const result = await action(`http://${host}${route}`);
    assert.ok(consumed, "Azure CLI did not retrieve the actual deployment parameters");
    return result;
  } finally {
    await new Promise((accept, reject) => {
      server.close((error) => error ? reject(error) : accept());
      server.closeAllConnections();
    });
  }
}

async function exportCurrentPlan(request, repo, signal) {
  const project = join(directory, "VmTemplateExporter", "VmTemplateExporter.csproj");
  await runProcess("dotnet", ["build", project, "--verbosity", "quiet"],
    { cwd: repo, timeout: 600_000, signal, includeStdoutOnError: true });
  return parseJson(await runProcess("dotnet",
    [join(repo, "artifacts", "Debug", "BicepCreateDemo", "VmTemplateExporter.dll")],
    { input: JSON.stringify(request), cwd: repo, signal }), "Customization exporter");
}

export async function runLiveDemo(options, dependencies = {}) {
  const { subscriptionId, group, reportPath, bindingsDirectory, repo } = options;
  assert.equal(options.authorized, true, "Live execution requires explicit provisioning/cost/cleanup authorization");
  assert.match(subscriptionId, /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i, "Invalid authorized subscription");
  assert.match(group, /^scenario-vm-bicep-demo-[a-f0-9]{12}$/, "Only a fresh uniquely named demo group is allowed");
  assert.ok(reportPath.endsWith(`live-${group.slice(-12)}.json`), "Report must identify this owned run");
  const azure = dependencies.azure ?? runAzureCli;
  const plan = dependencies.plan ?? exportCurrentPlan;
  const compile = dependencies.compile ?? compileCapturedPlan;
  const pause = dependencies.sleep ?? sleep;
  const now = dependencies.now ?? Date.now;
  const log = dependencies.log ?? console.log;
  const password = `Ax!9${randomBytes(24).toString("hex").toUpperCase()}`;
  const secrets = [password];
  const redact = (text) => secrets.reduce((value, secret) => value.split(secret).join("<redacted>"), String(text));
  const noSecrets = (value) => {
    const text = JSON.stringify(value);
    assert.ok(!secrets.some((secret) => text.includes(secret)), "Sensitive value rejected before output");
  };
  const report = { startedUtc: new Date().toISOString(), group, subscriptionId, status: "Failed",
    cleanup: "not-needed", deploymentCommandInvocations: 0 };
  const run = group.slice(-12);
  let owned = false, executionError, cleanupError;
  const az = async (args, timeout, cleanup = false) => {
    if (!cleanup) options.signal?.throwIfAborted();
    const scoped = [...args, "--subscription", subscriptionId, "--output", "json", "--only-show-errors"];
    const display = scoped.map((value) => /^[a-z0-9._:/=-]+$/i.test(value) ? value : `'${value.replaceAll("'", "''")}'`);
    log(`COMMAND: az ${display.join(" ")}`);
    return azure(scoped, timeout, cleanup ? undefined : options.signal);
  };
  const exists = async () => {
    const value = await az(["group", "exists", "--name", group]);
    assert.equal(typeof value, "boolean", "Azure CLI group existence result must be boolean");
    return value;
  };
  mkdirSync(dirname(reportPath), { recursive: true });
  try {
    const auth = await az(["account", "get-access-token", "--resource", "https://management.azure.com/"]);
    assert.ok(typeof auth.accessToken === "string" && auth.accessToken.length > 0, "ARM authorization is missing");
    secrets.push(auth.accessToken);
    assert.equal(auth.subscription.toLowerCase(), subscriptionId.toLowerCase(), "Token subscription mismatch");
    assert.ok(Number.isFinite(auth.expires_on) && auth.expires_on * 1000 > Date.now(), "ARM authorization expired");
    const exported = await plan({ subscriptionId, resourceGroup: group, password, accessToken: auth.accessToken,
      expiresOn: new Date(auth.expires_on * 1000).toISOString(), tenantId: auth.tenant }, repo, options.signal);
    assert.equal(exported.plannedResourceCount, 5);
    assert.equal(exported.planningForwardedMutations, 0);
    noSecrets(exported.command);
    log(`VM CREATE INPUTS (customization planning only): ${exported.command.join(" ")}`);
    const compiled = await compile(exported.capture, bindingsDirectory);
    noSecrets(compiled.source);
    noSecrets(compiled.template);
    const bicepPath = reportPath.replace(/\.json$/, ".bicep");
    const templatePath = reportPath.replace(/\.json$/, ".arm.json");
    writeFileSync(bicepPath, compiled.source, { flag: "wx" });
    writeFileSync(templatePath, JSON.stringify(compiled.template, null, 2), { flag: "wx" });
    Object.assign(report, { command: exported.command, plannedResourceCount: exported.plannedResourceCount,
      planningForwardedMutations: exported.planningForwardedMutations, imageMetadataReads: exported.imageMetadataReads,
      edges: compiled.edges, templateSha256: compiled.templateSha256, templatePath, bicepPath });
    log(`EXPORTED: ${bicepPath}\nEXPORTED: ${templatePath}`);
    if (await exists()) throw new Error("The demo will not adopt or delete a pre-existing resource group");
    owned = true;
    await az(["group", "create", "--name", group, "--location", "westus2", "--tags", `azclipsDemoRun=${run}`]);
    const deployment = await withDeploymentParameters(compiled.parameters, async (uri) => {
      report.deploymentCommandInvocations++;
      return az(["deployment", "group", "create", "--resource-group", group, "--name", `vm-demo-${run}`,
        "--template-file", templatePath, "--parameters", uri, "--mode", "Incremental"], 30 * 60_000);
    });
    assert.equal(deployment.properties?.provisioningState, "Succeeded", "Deployment did not succeed");
    const vm = await az(["vm", "show", "--resource-group", group, "--name", "scenario-vm", "--show-details"]);
    assert.equal(vm.id?.toLowerCase(),
      `/subscriptions/${subscriptionId}/resourceGroups/${group}/providers/Microsoft.Compute/virtualMachines/scenario-vm`.toLowerCase(),
      "VM readback does not identify the owned VM");
    assert.equal(vm.provisioningState, "Succeeded", "VM provisioning did not succeed");
    noSecrets(vm);
    report.vm = vm;
    log(`VM RESPONSE (az vm show --show-details):\n${JSON.stringify(vm, null, 2)}`);
  } catch (error) {
    executionError = redact(error.message);
    report.error = executionError;
  } finally {
    if (owned) {
      log(`CLEANUP: deleting owned group ${group}, including its VM and network resources.`);
      const deadline = now() + 15 * 60_000;
      const remaining = () => {
        const value = deadline - now();
        assert.ok(value > 0, "Owned-group cleanup timed out");
        return value;
      };
      try {
        const present = await az(["group", "exists", "--name", group], remaining(), true);
        assert.equal(typeof present, "boolean", "Cleanup existence result must be boolean");
        if (present) {
          const owner = await az(["group", "show", "--name", group, "--query", "tags.azclipsDemoRun"], remaining(), true);
          assert.equal(owner, run, "Cleanup refuses a group without this run's ownership tag");
          await az(["group", "delete", "--name", group, "--yes", "--no-wait"], remaining(), true);
        }
        while (true) {
          const present = await az(["group", "exists", "--name", group], remaining(), true);
          assert.equal(typeof present, "boolean", "Cleanup existence result must be boolean");
          if (!present) break;
          await pause(Math.min(5_000, remaining()));
        }
        report.cleanup = "confirmed-absent";
      } catch (error) {
        cleanupError = redact(error.message);
        report.cleanup = "failed";
        report.cleanupError = cleanupError;
      }
    }
    report.status = !executionError && report.cleanup === "confirmed-absent" ? "Passed" : "Failed";
    report.completedUtc = new Date().toISOString();
    noSecrets(report);
    writeFileSync(reportPath, JSON.stringify(report, null, 2), { flag: "wx" });
    log(`Cleanup: ${report.cleanup}. Report: ${reportPath}`);
  }
  if (executionError || cleanupError) throw new Error([executionError, cleanupError].filter(Boolean).join("; cleanup: "));
  return report;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const interruption = new AbortController();
  const interrupt = (signal) => interruption.abort(new Error(`Demo interrupted by ${signal}`));
  const onInterrupt = () => interrupt("SIGINT");
  const onTerminate = () => interrupt("SIGTERM");
  process.on("SIGINT", onInterrupt);
  process.on("SIGTERM", onTerminate);
  try {
    await runLiveDemo({
      authorized: process.env.AZCLIPS_VM_BICEP_DEMO_AUTHORIZED === "1",
      subscriptionId: process.env.AZCLIPS_VM_BICEP_LIVE_SUBSCRIPTION,
      group: process.env.AZCLIPS_VM_BICEP_DEMO_GROUP,
      reportPath: process.env.AZCLIPS_VM_BICEP_DEMO_REPORT,
      bindingsDirectory: process.env.AZCLIPS_VM_BICEP_DEMO_BINDINGS,
      repo: resolve(directory, "..", ".."),
      signal: interruption.signal,
    });
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  } finally {
    process.off("SIGINT", onInterrupt);
    process.off("SIGTERM", onTerminate);
  }
}

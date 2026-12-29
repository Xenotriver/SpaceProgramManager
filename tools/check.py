"""Run focused checks or the CI suites against existing baked fixtures."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SUPPLY = ("Supply", "RecoveryTests", "MaterialLedgerTests", "TerminalQueueTests")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_subparsers(dest="mode", required=True)
    modes.add_parser("focus").add_argument("area", choices=["supply", "rendering", "pipeline"])
    modes.add_parser("perf")
    modes.add_parser("full")
    args = parser.parse_args()
    target = getattr(args, "area", args.mode)
    logs = Path(tempfile.mkdtemp(prefix="eonward-check-"))
    print(f"Logs: {logs}", flush=True)
    env = dict(os.environ, RUNNER_TEMP=logs.as_posix(), SPM_REQUIRE_DATA="1",
               DOTNET_CLI_UI_LANGUAGE="en-US", SPM_SUPPLY_BENCHMARK="0")
    env["SPM_DATA"] = Path(env.get("SPM_DATA") or ROOT / "data").resolve().as_posix()

    def run(label, *cmd, marker=None):
        path = logs / f"{label}.log"
        with path.open("wb") as out:
            result = subprocess.run(cmd, cwd=ROOT, env=env, stdout=out, stderr=subprocess.STDOUT)
        lines = path.read_text(errors="replace", encoding="utf-8").splitlines()
        hits = [line.strip() for line in lines if marker and marker in line]
        if result.returncode or (marker and not hits):
            print(f"FAIL {label} (exit {result.returncode}, expected {marker or 'success'})", file=sys.stderr)
            start = next((i for i, line in enumerate(lines)
                          if any(key in line for key in ("[FAIL]", ": error ", "FAIL:", "ERROR:"))),
                         max(0, len(lines) - 15))
            print("\n".join(lines[start:start + 15]), file=sys.stderr)
            raise SystemExit(result.returncode or 1)
        detail = " | ".join(hits[:3]) if len(hits) <= 3 else f"{len(hits)} checks"
        if label == "pipeline":
            detail += " " + lines[-1]
        print(f"PASS {label} {detail}".rstrip(), flush=True)

    full = target == "full"
    if full or target == "pipeline":
        run("pipeline", sys.executable, "-m", "unittest", "discover", "-s", "pipeline/tests",
            "-p", "test_*.py", "-v", marker="Ran ")
    if full or target == "rendering":
        godot = env.get("GODOT_BIN") or shutil.which("godot")
        if not godot:
            parser.error("Set GODOT_BIN to Godot .NET")
        env["GODOT_BIN"] = Path(godot).resolve().as_posix()
        run("build", "dotnet", "build", "SpaceProgramManager.slnx")
    test = ["dotnet", "test", "Sim.Tests/Sim.Tests.csproj"]
    if full:
        run("simulation", *test, "--no-build", marker="Passed!")
        run("smoke", "bash", "tools/smoke.sh", marker="frame budget:")
    elif target == "supply":
        filters = "|".join(f"FullyQualifiedName~{name}" for name in SUPPLY)
        run("supply", *test, "--filter", filters, marker="Passed!")
    elif target == "perf":
        env["SPM_SUPPLY_BENCHMARK"] = "1"
        run("perf", *test, "-c", "Release", "--filter", "FullyQualifiedName~SupplyScaleTests",
            "--logger", "console;verbosity=detailed", marker="ms/step")
    elif target == "rendering":
        for body, view, region in [("moon", "globe", "589971619905011711"),
                                   ("mars", "region", "589971619905011711"),
                                   ("earth", "area", "590500691156402175")]:
            run(view, env["GODOT_BIN"], "--headless", "--path", "Game", "--", "--fresh",
                "--nosave", f"--save={logs / view}", f"--body={body}", f"--view={view}",
                f"--region={region}", "--frame-budget=20", "--frames=30", marker="frame budget:")


if __name__ == "__main__":
    try:
        main()
    except OSError as error:
        sys.exit(str(error))

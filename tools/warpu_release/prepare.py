"""Assemble only the outputs of two successful, matching WarpU runs."""
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import time
import zipfile

OUT = Path("out")
REPO = "onesparecycle/WarpUHome"


def check(ok, message):
    """Stop before publication when provenance is incomplete."""
    if not ok:
        raise ValueError(message)


def validate(spec, branch):
    """Keep release candidates on develop and stable deliveries on main."""
    m = re.fullmatch(r"warpu-v(20[0-9]{2}\.[0-9]{4}\.[0-9]+)(-rc\.[1-9][0-9]*)?", spec["tag"])
    check(m and branch == ("develop" if m[2] else "main"), "Incorrect tag or branch")
    check(re.fullmatch("[0-9a-f]{40}", spec["source"]), "Expected full commit")
    for key in ("windows", "lab"):
        check(type(spec[key]) is int and spec[key] > 0, "Invalid run")
    return m[1]


def api(path):
    """Read the fixed fork using the job's read-only token."""
    return json.loads(subprocess.check_output(["gh", "api", f"repos/{REPO}/{path}"]))


def verify_run(run, source, workflow):
    """Reject forks, PR builds, other revisions and other workflow files."""
    check(run["event"] in ("push", "workflow_dispatch") and
          run["head_repository"]["full_name"] == REPO and
          run["head_branch"] in ("develop", "main") and
          run["head_sha"] == source and run["path"] == f".github/workflows/warpu-{workflow}.yml",
          "Run provenance mismatch")


def wait_for_run(number, source, workflow, required):
    """Wait for the independent Windows and lab checks before granting write access."""
    base = f"actions/runs/{number}"
    for _ in range(120):
        run = api(base)
        verify_run(run, source, workflow)
        if run["status"] == "completed":
            check(run["conclusion"] == "success", f"Failed run {number}")
            jobs = api(base + "/jobs?per_page=100")["jobs"]
            successful = {job["name"] for job in jobs if job["conclusion"] == "success"}
            check(required <= successful, f"Missing checks {required - successful}")
            return api(base + "/artifacts?per_page=100")["artifacts"]
        time.sleep(30)
    raise TimeoutError(number)


def sha(path):
    """Compute a digest without buffering the installer in memory."""
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def download(artifacts, name, target, source):
    """Preserve the exact zip and check the GitHub Actions artifact digest."""
    item, = [a for a in artifacts if a["name"] == name and not a["expired"]]
    check(item["workflow_run"]["head_sha"] == source, name)
    with target.open("wb") as stream:
        subprocess.run(["gh", "api", f"repos/{REPO}/actions/artifacts/{item['id']}/zip"],
                       stdout=stream, check=True)
    check("sha256:" + sha(target) == item["digest"], name)
    with zipfile.ZipFile(target) as archive:
        check(archive.testzip() is None, name)
        return archive.namelist()


def check_lab(files, table, *, network):
    """Match the shipped decoder catalog and require replay sources for Network Lab releases."""
    check({"LICENSE", "client-fixture/LICENSE", "WarpU Lab.exe", "lab-source.txt",
           "tools/warpu_lab/dashboard.py", "tools/warpu_lab/decoder_lab.py",
           "tools/warpu_lab/sender_report.py", "tools/warpu_lab/advisor.py",
           "tools/warpu_lab/paired_frames.py", "tools/warpu_lab/paired-frames.md",
           "client-fixture/src/wiiu/decoder_cases.inc"} <= set(files), "Incomplete lab")
    names = []
    for line in table.splitlines():
        if line and not line.startswith("//"):
            match = re.fullmatch(r'\{"(\d{3,4}p(?:30|60)-c[01]s[124]r[13])",(?:\d+,){4}0x[a-f0-9]{8}u\},', line)
            check(match, "Unknown decoder table entry")
            names.append("client-fixture/samples/decoder/" + match[1] + ".wdb")
    expected = (19,) if network else (13, 19)
    check(len(set(names)) == len(names) and len(names) in expected, "Unexpected decoder catalog")
    clips = [f for f in files if f.startswith("client-fixture/samples/decoder/") and f.endswith(".wdb")]
    check(sorted(clips) == sorted(names), "Decoder clips do not match the catalog")
    if network:
        check({"tools/warpu_lab/network_lab.py", "client-fixture/tools/decoder_report.py",
               "client-fixture/tools/network_lab/report.py", "client-fixture/tools/network_lab/rtplab.exe",
               "client-fixture/tools/network_lab/windows.ps1", "client-fixture/tools/network_lab/build.sh",
               "client-fixture/tools/network_lab/replay.c", "client-fixture/tests/network/test_replay.py",
               "client-fixture/third_party/moonlight-common-c/src/RtpVideoQueue.c",
               "client-fixture/third_party/moonlight-common-c/reedsolomon/rs.c",
               "client-fixture/third_party/moonlight-common-c/enet/include/enet/enet.h"} <= set(files),
              "Incomplete Network Lab")


def main():
    """Package verified binaries and source into a flat release directory."""
    spec = json.loads(Path("releases/warpu.json").read_text())
    version = validate(spec, os.environ["GITHUB_REF_NAME"])
    source = spec["source"]
    subprocess.run(["git", "merge-base", "--is-ancestor", source, "HEAD"], check=True)
    setup = subprocess.check_output(["git", "show", source + ":packaging/warpu/native/Setup.iss"], text=True)
    check("AppVersion=" + version in setup.splitlines(), "Version mismatch")
    subprocess.run(["bash", "tools/warpu_release/sources.sh"], env=dict(os.environ, SOURCE=source), check=True)
    lab = wait_for_run(spec["lab"], source, "lab", {"compare", "session-zero", "decoder-client"})
    files = download(lab, "WarpU-Auto-Lab", OUT / "WarpU-Auto-Lab.zip", source)
    # Select the contract from the tested host revision, never from potentially missing ZIP members.
    network = bool(subprocess.check_output(["git", "ls-tree", "--name-only", source, "--",
                                            "tools/warpu_lab/network_lab.py"]))
    with zipfile.ZipFile(OUT / "WarpU-Auto-Lab.zip") as archive:
        table = archive.getinfo("client-fixture/src/wiiu/decoder_cases.inc")
        check(table.file_size <= 4096, "Oversized decoder catalog")
        check_lab(files, archive.read(table).decode("ascii"), network=network)
        check(archive.read("lab-source.txt").decode("ascii").strip() == source, "Dashboard revision")
    windows = wait_for_run(spec["windows"], source, "windows", {
        "doctor", "checks", "windows / WarpUHome-x64", "windows / Upstream-x64", "preview / preview", "setup", "upgrade"})
    portable = OUT / "WarpU-Home-Portable-x64.zip"
    files = download(windows, "WarpU-Home-Windows-x64", portable, source)
    check({"sunshine.exe", "Start-WarpU-Home.cmd", "WarpU-Home-LICENSE.txt",
           "msys2-packages.txt", "notices/WarpU-LAN-MIT"} <= set(files), "Incomplete portable")
    check(not any(re.search(r"(?i)\.(sys|inf|cat|msi)$|(?:virtualhid|broker)[^/]*\.exe$", f)
                  for f in files), "Review unexpected portable driver")
    with zipfile.ZipFile(portable) as z:
        check(z.read("WarpU-Home-version.txt").decode().strip() == version, "Portable version")
        check(z.read("WarpU-Home-source.txt").decode("utf-8-sig").splitlines()[0] == source, "Commit")
        binary_hash = hashlib.sha256(z.read("sunshine.exe")).hexdigest()
    exe = "WarpU-Home-Setup-x64.exe"
    installer = Path("setup.zip")
    download(windows, "WarpU-Home-Setup-x64", installer, source)
    with zipfile.ZipFile(installer) as z:
        for name in (exe, "COMPONENTS.csv"):
            (OUT / name).write_bytes(z.read(name))
        check(z.read("SHA256SUMS").decode().split() == [sha(OUT / exe).upper(), exe], "Setup integrity")
    with (OUT / "COMPONENTS.csv").open(encoding="utf-8-sig") as f:
        inventory = {row["Path"]: row["SHA256"].lower() for row in csv.DictReader(f)}
    check(inventory["WarpUHost.exe"] == binary_hash and "WarpUHome.exe" in inventory, "Host mismatch")
    check(not any(f.lower().endswith("sunshinesvc.exe") for f in inventory), "Unwanted service")
    base = f"https://github.com/{REPO}"
    notes = Path("releases/warpu.md").read_text()
    notes += f"\n[Build]({base}/actions/runs/{spec['windows']}) · [Auto Lab]({base}/actions/runs/{spec['lab']})"
    notes += f" · [Source]({base}/tree/{source}) · [Инструкция]({base}/blob/{source}/docs/warpu/native.md)\n"
    (OUT / "Release-notes.md").write_text(notes)
    (OUT / "build.json").write_text(json.dumps(spec, indent=2) + "\n")
    sums = "".join(f"{sha(p)}  {p.name}\n" for p in sorted(OUT.iterdir()) if p.name != "SHA256SUMS")
    (OUT / "SHA256SUMS").write_text(sums)


if __name__ == "__main__":
    main()

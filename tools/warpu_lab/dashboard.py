# SPDX-License-Identifier: GPL-3.0-only
"""Windows operator console for a physical WarpU Auto Lab session."""

import concurrent.futures
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
import uuid
import webbrowser
import zipfile

HERE = Path(__file__).resolve().parent
BASE = HERE.parents[1]
sys.path.insert(0, str(HERE))
import compare as lab

TOOLS = BASE / "client-fixture" / "tools"
PYTHON = Path(sys.executable)
CAMERA = BASE / ".camera" / "Scripts" / "python.exe"
MODES = ("GamePad live", "Camera")
PROFILES = {
    "gamepad": "Wii U GamePad",
    "tv": "Wii U TV",
    "tv1080": "Wii U TV · experimental",
    "mac720": "MacBook 12 · 720p",
    "mac900": "MacBook 12 · 900p",
}


def stage(artifacts, dest):
    """Import only the three known files from each Actions download."""
    for name in ("Upstream", "WarpUHome"):
        stem = f"build-{name}-x64"
        folder = dest / stem
        folder.mkdir()
        entries = {"commit.txt": 256, "SHA256SUMS": 4096,
                   f"Sunshine-{name}-x64-lite.zip": 512 * 1024**2}
        archive = artifacts / (stem + ".zip")
        if archive.is_file():
            with zipfile.ZipFile(archive) as z:
                for key, limit in entries.items():
                    lab.require(z.namelist().count(key) == 1 and z.getinfo(key).file_size <= limit,
                                f"Invalid or missing {key} in {archive.name}")
                    with z.open(key) as src, (folder / key).open("xb") as out:
                        shutil.copyfileobj(src, out)
        else:
            for key, limit in entries.items():
                source = artifacts / stem / key
                lab.require(source.stat().st_size <= limit, f"Unexpected size of {key}")
                shutil.copyfile(source, folder / key)


def create(root, artifacts, profile, peer, encoder, link, method, revision):
    """Prepare a fresh session pinned to the Actions revision of the dashboard."""
    lab.require(profile in PROFILES and method in MODES, "Unknown device or method")
    lab.require(profile == "gamepad" or method == MODES[1], "Select Camera for TV or Mac")
    lab.require(root.parent.is_dir() and not root.exists(), "Use a new local session")
    with tempfile.TemporaryDirectory(dir=root.parent) as tmp:
        staged = Path(tmp)
        stage(artifacts, staged)
        sha = (staged / "build-WarpUHome-x64/commit.txt").read_text().strip()
        lab.require(sha == revision, "Lab and WarpU Home must come from the same commit")
        lab.prepare(root, staged, profile, peer, encoder, link)
    # Packages came from an ephemeral staging directory. Retain the source folder.
    plan = lab.read(root / "plan.json")
    for build in plan["builds"].values():
        del build["package"]
    plan["method"] = "live" if method == MODES[0] else "camera"
    plan["artifacts"] = str(artifacts)
    (root / "plan.json").write_text(json.dumps(plan, indent=2), encoding="utf-8")


def next_trial(root):
    """Resume only a contiguous, matching set of validated measurements."""
    plan = lab.read(root / "plan.json")
    sha = lab.digest(root / "plan.json")
    trial = 1
    for n, arm in enumerate(lab.ORDER, 1):
        folder = root / str(n)
        if folder.exists():
            lab.require(n == trial, "Trial order changed. Review the session folder.")
            if (folder / "metrics.json").exists():
                result = lab.read(folder / "metrics.json")
                lab.require(result["plan"] == sha and result["arm"] == arm and
                            result["method"] == plan["method"], f"Check trial {n}")
                trial += 1
    return trial


def command(root, action, n=None, movie=None):
    """Launch Python directly, never interpret user-supplied values as shell commands."""
    python = CAMERA if movie or action == "target" else PYTHON
    args = [str(python), "-B", str(HERE / "compare.py"), "--tools", str(TOOLS),
            "--root", str(root), action]
    if n is not None:
        args.append(str(n))
    if movie:
        args.extend(["--movie", str(movie)])
    return args


def run_tool(args):
    """Run a non-interactive operation with bounded diagnostic output."""
    result = subprocess.run(args, cwd=BASE, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW,
                            env=dict(os.environ, PYTHONIOENCODING="utf-8"))
    output = result.stdout.decode("utf-8", "replace")
    lab.require(result.returncode == 0, output[-1500:] or "Tool failed")
    return output


def camera_setup():
    """Install pinned wheels into a dedicated local environment after confirmation."""
    run_tool([str(PYTHON), "-I", "-m", "venv", str(BASE / ".camera")])
    run_tool([str(CAMERA), "-I", "-m", "pip", "--isolated", "install",
              "--only-binary=:all:", "-r", str(HERE / "requirements.txt")])
    run_tool([str(CAMERA), "-I", "-c", "import cv2, av, numpy"])
    (BASE / ".camera/ready").write_text(lab.digest(HERE / "requirements.txt"))


def camera_ready():
    """Do not treat an interrupted installation as successful."""
    ready = BASE / ".camera/ready"
    return CAMERA.exists() and ready.exists() and ready.read_text() == lab.digest(HERE / "requirements.txt")


def render_report(report):
    """Keep the paired observations visible. Three pairs do not establish causality."""
    rows = ["Metric                           A         B    Paired B−A    Individual differences"]
    for name, row in report["metrics"].items():
        pairs = "  ".join(f"{p:+.2f}" for p in row["pairs"])
        rows.append(f"{name:<28} {row['A']:8.2f}  {row['B']:8.2f}  {row['paired_delta']:+10.2f}    {pairs}")
    return "\n".join(rows)


class Dashboard:
    """One workflow, six operator-confirmed trials, no changes to installed hosts."""

    def __init__(self, window):
        self.window = window
        self.pool = concurrent.futures.ThreadPoolExecutor(max_workers=1)
        self.busy = False
        self.host = self.capture = self.root = None
        self.n = 1
        window.title("WarpU Lab 2.0")
        window.protocol("WM_DELETE_WINDOW", self.close)
        window.option_add("*Font", "{Segoe UI} 10")
        ttk.Style().configure("TButton", padding=(9, 6))
        self.shell = ttk.Frame(window, padding=24)
        self.shell.pack(fill="both", expand=True)
        self.heading = ttk.Label(self.shell, font=("Segoe UI", 19, "bold"), foreground="#14334b")
        self.heading.pack(anchor="w")
        self.body = ttk.Frame(self.shell)
        self.body.pack(fill="both", expand=True, pady=12)
        self.status = ttk.Label(self.shell, wraplength=670, foreground="#195f5b")
        self.status.pack(anchor="w")
        self.setup()

    def screen(self, title):
        for widget in self.body.winfo_children():
            widget.destroy()
        self.heading.configure(text=title)
        self.status.configure(text="")

    def line(self, text):
        ttk.Label(self.body, text=text, wraplength=680, justify="left").pack(anchor="w", pady=6)

    def button(self, text, callback):
        ttk.Button(self.body, text=text, command=callback).pack(anchor="w", pady=4)

    def setup(self):
        self.screen("Compare Sunshine and WarpU Home")
        self.line("Six trials on one device   ·   A  B  B  A  A  B\nUse the same scene, network and client settings for every run.")
        self.values = []
        for label, options in [
            ("Device", list(PROFILES.values())), ("Measurement", MODES),
            ("Hardware encoder", ["nvenc", "quicksync", "amdvce"]),
            ("Network", ["wired", "wifi24", "wifi5"]), ("Client IPv4 address", None)
        ]:
            row = ttk.Frame(self.body)
            row.pack(anchor="w", pady=4)
            ttk.Label(row, text=label, width=24).pack(side="left")
            value = tk.StringVar()
            self.values.append(value)
            if options:
                box = ttk.Combobox(row, textvariable=value, width=34, state="readonly", values=options)
                box.current(0)
            else:
                box = ttk.Entry(row, textvariable=value, width=36)
            box.pack(side="left")
        self.values[0].trace_add("write", lambda *_: self.values[1].set(
            MODES[0] if self.values[0].get() == PROFILES["gamepad"] else MODES[1]))
        self.line("Select a folder with the two trusted GitHub downloads, build-Upstream-x64.zip and build-WarpUHome-x64.zip. Keep your session private.")
        self.button("Choose builds and prepare", self.prepare)
        self.button("Resume a local session", self.resume)
        self.button("Wii U decoder benchmark", self.decoder)
        self.button("Inspect sender timing", self.sender)
        self.button("Read the test procedure", lambda: os.startfile(BASE / "docs/warpu/auto-lab.md"))

    def sender(self):
        if self.busy:
            return
        self.screen("Inspect sender timing")
        self.line("Choose a completed WarpU trace with frames.csv, batches.csv and summary.csv. This measures software send calls on the PC.")
        self.line("No client latency, recovery or Wi-Fi performance can be inferred from these files alone.")
        self.button("Trace instructions", lambda: os.startfile(BASE / "docs/warpu/telemetry.md"))

        def analyze(simulate):
            if self.busy:
                return
            folder = filedialog.askdirectory(title="Completed trace from a single stream")
            if not folder:
                return
            dest = Path(folder) / ("sender-" + uuid.uuid4().hex[:8] + ".json")
            args = [str(PYTHON), "-B", str(HERE / "sender_report.py"), folder, "--out", str(dest)]
            if simulate:
                args.append("--replay")

            def done(_):
                row = lab.read(dest)["measured_sender"]["all"]
                self.status.configure(text=f"{row['frames']} frames, {row['queued_frames']} queued. "
                                      f"Sender p95 {row['sender_us']['p95']} µs. Saved {dest}")

            self.job("Checking all frames and batches…", lambda: run_tool(args), done)

        self.button("Measure sender trace", lambda: analyze(False))
        self.line("Optional offline simulation    /    20 Mbps, 32 packets, 1% random loss and periodic bursts. The model never touches your network.")
        self.button("Measure and simulate", lambda: analyze(True))
        self.button("Back", lambda: None if self.busy else self.setup())

    def decoder(self):
        if self.busy:
            return
        self.screen("Wii U decoder benchmark")
        self.line("Test local hardware before streaming. Stage the 13 verified clips in a new folder. Copy only the decoder folder to a matching WarpU installation.")
        tool = [str(PYTHON), "-B", str(HERE / "decoder_lab.py")]

        def pack():
            folder = filedialog.askdirectory(title="Select a local parent folder")
            if folder:
                dest = Path(folder) / ("WarpU-SD-" + uuid.uuid4().hex[:8])
                self.job("Verifying the clip table…", lambda: run_tool(tool + ["pack", str(dest)]),
                         lambda _: os.startfile(dest))

        def report():
            files = filedialog.askopenfilenames(title="Choose one or three independent decoder CSVs",
                                                filetypes=[("Decoder CSV", "*.csv")])
            if not files:
                return
            output = Path(files[0]).parent / ("decoder-report-" + uuid.uuid4().hex[:8] + ".json")
            self.job("Validating complete decoder runs…",
                     lambda: run_tool(tool + ["report", *files, "--out", str(output)]),
                     lambda _: self.status.configure(text="Saved " + str(output)))

        self.button("Prepare clips", pack)
        self.button("Read benchmark instructions", lambda: os.startfile(HERE / "decoder-lab.md"))
        self.line("On Wii U turn Live off. Press Down, ZR, Plus from Home. Press X for all 28 cases. Repeat three times, then import the CSV files.")
        self.button("Import measurements", report)
        self.button("Back", lambda: None if self.busy else self.setup())

    def job(self, label, work, done):
        if self.busy:
            return
        self.busy = True
        self.status.configure(text=label)
        task = self.pool.submit(work)

        def poll():
            if not task.done():
                self.window.after(150, poll)
                return
            self.busy = False
            self.status.configure(text="")
            try:
                done(task.result())
            except Exception as exc:
                messagebox.showerror("Auto Lab stopped", str(exc))
        poll()

    def prepare(self):
        if self.busy:
            return
        device, mode, encoder, network, peer = [v.get().strip() for v in self.values]
        profile = next(k for k, v in PROFILES.items() if v == device)
        folder = filedialog.askdirectory(title="Folder with both trusted Actions downloads")
        if not folder:
            return
        path = Path(os.environ["LOCALAPPDATA"]) / "WarpU Lab" / "sessions"
        path.mkdir(parents=True, exist_ok=True)
        root = path / uuid.uuid4().hex[:12]

        def build():
            revision = (BASE / "lab-source.txt").read_text().strip()
            create(root, Path(folder), profile, peer, encoder, network, mode, revision)
            return root
        self.job("Verifying and unpacking both hosts…", build, self.load)

    def resume(self):
        if self.busy:
            return
        path = Path(os.environ["LOCALAPPDATA"]) / "WarpU Lab" / "sessions"
        folder = filedialog.askdirectory(title="Your own trusted session only", initialdir=path)
        if folder:
            try:
                self.load(Path(folder))
            except Exception as exc:
                messagebox.showerror("Cannot resume", str(exc))

    def load(self, root):
        plan = lab.read(root / "plan.json")
        lab.require(plan["builds"]["B"]["commit"] == (BASE / "lab-source.txt").read_text().strip(),
                    "Resume with the original dashboard")
        for arm in "AB":
            exe = (root / plan["builds"][arm]["exe"]).resolve()
            lab.require(exe.name.lower() == "sunshine.exe" and exe.is_relative_to((root / arm).resolve()),
                        "Unexpected host path")
        n = next_trial(root)
        self.n, self.plan, self.root = n, plan, root
        self.camera = plan["method"] == "camera"
        self.draw()

    def draw(self):
        if self.n > len(lab.ORDER):
            self.finish()
            return
        arm = lab.ORDER[self.n - 1]
        profile = self.plan["profile"]
        _, w, h, bitrate = lab.PROFILES[profile]
        self.screen(f"Trial {self.n} of 6    /    {arm}    {'Sunshine' if arm == 'A' else 'WarpU Home'}")
        self.line(f"{PROFILES[profile]}   ·   {self.plan['peer']}   ·   {self.plan['link']}   ·   {self.plan['encoder']}\n{w} × {h}   ·   H.264   ·   60 fps   ·   {bitrate} kbps")
        folder = self.root / str(self.n)
        if self.camera and not camera_ready():
            self.line("Camera analysis needs OpenCV, PyAV and NumPy. Download the pinned packages from PyPI into this lab folder.")
            self.button("Download camera tools", lambda: self.job("Installing camera packages…", camera_setup, lambda _: self.draw()))
        elif not folder.exists() and self.host is None:
            self.line("Exit installed hosts and stop the Sunshine service. Only start builds you trust on a private home network. Pair a test client. This may replace its saved pairing with the normal host.")
            self.line("1080p60 requires a passing local Decoder Benchmark." if profile == "tv1080" else "Connect only one client. Use the same display and disable HDR and automatic bitrate.")
            self.button("Start portable host", self.start_host)
        elif self.host is not None:
            self.line("Wait for the host console. Pair on trial 1 only. Leave the host console open until capture ends.")
            self.button("Open local pairing page", lambda: webbrowser.open("https://localhost:47990"))
            if self.camera:
                self.line("Open Desktop. Warm up 15 seconds. Record both screens at 120 or 240 fps, host on the left. Start the pattern while recording.")
                self.button("Show timed pattern", self.start_capture)
            else:
                self.line("On Wii U open the Live test. Start the trial below and type the code in its console. Return to the motion scene during warm-up.")
                self.button("Open motion scene", lambda: webbrowser.open((BASE / "client-fixture/server/motion.html").as_uri()))
                self.button("Start 75-second Live capture", self.start_capture)
            self.line("When capture finishes, disconnect the client and press Ctrl+C in the host console.")
        else:
            self.line("Check the previous host has stopped. For a failed trial, move its numbered folder outside this session and refresh. Do not remove private.")
            self.button("Choose original movie and measure" if self.camera else "Validate Live measurements", self.measure)
            self.button("Refresh session", lambda: self.load(self.root) if not self.busy else None)
        self.button("Open private session folder", lambda: os.startfile(self.root))
        self.status.configure(text=f"Session   {self.root.name}    ·    A  B  B  A  A  B")

    def launch(self, action):
        try:
            return subprocess.Popen(command(self.root, action, None if action == "target" else self.n),
                                    cwd=BASE, creationflags=subprocess.CREATE_NEW_CONSOLE)
        except OSError as exc:
            messagebox.showerror("Cannot start", str(exc))
            return None

    def start_host(self):
        if self.busy or self.host is not None:
            return
        self.host = self.launch("host")
        if self.host:
            self.draw()
            self.window.after(300, self.monitor)

    def monitor(self):
        if self.capture is not None and self.capture.poll() is not None:
            if self.capture.returncode:
                messagebox.showwarning("Capture stopped", "Check the test procedure and retry this trial.")
            self.capture = None
        if self.host.poll() is not None and self.capture is None:
            self.host = None
            self.draw()
            return
        self.window.after(300, self.monitor)

    def start_capture(self):
        if self.capture is None and self.host is not None and self.host.poll() is None:
            self.capture = self.launch("target" if self.camera else "live")

    def measure(self):
        if self.busy or self.host is not None:
            return
        movie = None
        if self.camera:
            movie = filedialog.askopenfilename(title="Original recording of both displays")
            if not movie:
                return
        args = command(self.root, "measure", self.n, movie)
        self.job("Validating host and client evidence…", lambda: run_tool(args), lambda _: self.load(self.root))

    def finish(self):
        self.screen("Six trials collected")
        report = self.root / "comparison.json"
        if report.exists():
            self.line("Medians and three paired differences. Review spread and camera resolution before drawing conclusions.")
            ttk.Label(self.body, text=render_report(lab.read(report)), font=("Consolas", 10)).pack(anchor="w")
            self.line("Share only comparison.json. Restore the normal host and verify your original pairing.")
            def advice():
                import advisor
                try:
                    note = advisor.advise(self.root, mode.get())
                    messagebox.showinfo("Offline advisor", note["message"])
                except (ValueError, KeyError, OSError) as exc:
                    messagebox.showerror("No recommendation", str(exc))
            mode = tk.StringVar(value="auto")
            ttk.Combobox(self.body, textvariable=mode, state="readonly",
                         values=["auto", "quality", "latency"]).pack(anchor="w")
            self.button("Suggest settings for the next trial", advice)
            self.button("Open results folder", lambda: os.startfile(self.root))
            self.button("New comparison", self.setup)
        else:
            self.line("Checking for repeated recordings and inconsistent settings…")
            self.button("Retry report", self.finish)
            self.job("Comparing all three pairs…", lambda: run_tool(command(self.root, "report")), lambda _: self.finish())

    def close(self):
        if self.host is not None or self.busy:
            messagebox.showinfo("Lab still running", "Wait for capture or processing to finish. Stop the host with Ctrl+C in its console.")
            return
        self.pool.shutdown(wait=False)
        self.window.destroy()


if __name__ == "__main__":
    app = tk.Tk()
    Dashboard(app)
    if "--smoke" in sys.argv:
        app.update()
        app.destroy()
    else:
        app.mainloop()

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
        style = ttk.Style()
        style.theme_use("clam")
        style.configure(".", font=("Segoe UI", 10), background="#ffffff", foreground="#15233c")
        style.configure("TButton", padding=(14, 7), borderwidth=0, background="#e6f4f2", foreground="#056659")
        style.map("TButton", background=[("active", "#cdeae5"), ("pressed", "#afd6cf")])
        style.configure("Go.TButton", background="#07685f", foreground="white", font=("Segoe UI", 10, "bold"))
        style.map("Go.TButton", background=[("active", "#085449")])
        style.configure("TCombobox", padding=4, arrowsize=14, fieldbackground="#f3f6fa")
        style.map("TCombobox", fieldbackground=[("readonly", "#f3f6fa")])
        style.configure("TEntry", padding=4)
        top = tk.Frame(window, bg="#15233c", padx=26, pady=14)
        top.pack(fill="x")
        tk.Label(top, text="WarpU", font=("Segoe UI", 16, "bold"), fg="#ffffff", bg="#15233c").pack(side="left")
        tk.Label(top, text="   /   AUTO LAB   2.0", font=("Segoe UI", 10, "bold"), fg="#6eecc6", bg="#15233c").pack(side="left")
        self.step = tk.Label(top, font=("Segoe UI", 9, "bold"), bg="#15233c", fg="white")
        self.step.pack(side="right")
        self.shell = ttk.Frame(window, padding=(26, 18, 26, 8))
        self.shell.pack(fill="both", expand=True)
        self.heading = ttk.Label(self.shell, font=("Segoe UI", 18, "bold"), foreground="#14334b")
        self.heading.pack(anchor="w")
        self.status = ttk.Label(self.shell, wraplength=628, foreground="#195f5b")
        self.status.pack(side="bottom", anchor="w")
        self.body = ttk.Frame(self.shell)
        self.body.pack(fill="both", expand=True, pady=6)
        window.minsize(722, 500)
        self.setup()

    def screen(self, title):
        for widget in self.body.winfo_children():
            widget.destroy()
        self.step.configure(text={"Compare Sunshine and WarpU Home": "HOST COMPARISON",
                                  "Wii U decoder benchmark": "LOCAL VIDEO",
                                  "Inspect sender timing": "NETWORK"}.get(title, "EXPERIMENT"))
        self.heading.configure(text=title)
        self.status.configure(text="")

    def line(self, text):
        ttk.Label(self.body, text=text, wraplength=630, justify="left").pack(anchor="w", pady=6)

    def button(self, text, callback):
        kind = "Go.TButton" if text.startswith(("Start", "Measure sender", "Prepare", "Import", "Show timed")) else "TButton"
        ttk.Button(self.body, text=text, command=callback, style=kind).pack(anchor="w", pady=4)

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
        self.line("Select the folder with both build ZIPs from one Windows comparison run.")
        actions = ttk.Frame(self.body)
        actions.pack(anchor="w", pady=(6, 14))
        ttk.Button(actions, text="Choose builds", command=self.prepare, style="Go.TButton").pack(side="left")
        ttk.Button(actions, text="Resume a session", command=self.resume).pack(side="left", padx=8)
        ttk.Button(actions, text="Instructions", command=lambda: self.guide(BASE / "docs/warpu/auto-lab.md")).pack(side="left")
        ttk.Separator(self.body).pack(fill="x", pady=5)
        extras = ttk.Frame(self.body)
        extras.pack(anchor="w", pady=9)
        ttk.Label(extras, text="Other tests", font=("Segoe UI", 10, "bold")).pack(side="left", padx=(0, 20))
        ttk.Button(extras, text="Wii U decoder", command=self.decoder).pack(side="left")
        ttk.Button(extras, text="Sender timing", command=self.sender).pack(side="left", padx=8)
        ttk.Button(extras, text="Parameter sweep", command=self.sweep).pack(side="left")

        ttk.Button(extras, text="Client logs", command=self.client).pack(side="left")

    def sweep(self):
        """Use one variable at a time on the same pair of builds."""
        if self.busy:
            return
        import sweep
        device, mode, encoder, link, peer = [v.get().strip() for v in self.values]
        profile = next(k for k, v in PROFILES.items() if v == device)
        self.screen("Compare two settings")
        self.line(f"{device}    /    {encoder}    /    {link}    /    {peer or 'Set the client address on the main screen'}")
        self.line("Choose one parameter. Each value gets its own six trials and separate pairing. Keep the scene, client and network unchanged.")
        choices = {**sweep.COMMON, **sweep.ENCODERS[encoder]}
        axis = ttk.Combobox(self.body, values=list(choices), state="readonly", width=33)
        axis.pack(anchor="w", pady=6)
        row = ttk.Frame(self.body)
        row.pack(anchor="w", pady=6)
        values = []
        for name in ("First", "Second"):
            ttk.Label(row, text=name).pack(side="left")
            value = ttk.Combobox(row, state="readonly", width=12)
            value.pack(side="left", padx=12)
            values.append(value)

        def refresh(*_):
            items = choices[axis.get()]
            for i, value in enumerate(values):
                value.configure(values=items)
                value.current(i if axis.get() != "fec_percentage" else (2, 4)[i])

        axis.current(0)
        axis.bind("<<ComboboxSelected>>", refresh)
        refresh()

        def begin():
            if self.busy:
                return
            a, b = [v.get() for v in values]
            if not peer or a == b:
                messagebox.showinfo("Two settings", "Set a client address on the main screen and choose distinct settings.")
                return
            builds = filedialog.askdirectory(title="Folder with both trusted Actions downloads")
            if not builds:
                return
            root = Path(os.environ["LOCALAPPDATA"]) / "WarpU Lab" / "sessions" / ("sweep-" + uuid.uuid4().hex[:8])
            args = [str(PYTHON), "-B", str(HERE / "sweep.py"), "prepare", str(root), builds,
                    profile, peer, encoder, link, "--axis", axis.get(), "--values", a, b,
                    "--method", "camera" if mode == "Camera" else "live"]
            self.job("Verifying both builds and preparing two series…", lambda: run_tool(args), lambda _: self.load(root / "01"))

        def summarize():
            if self.busy:
                return
            folder = filedialog.askdirectory(title="Parent folder of both completed series")
            if folder:
                args = [str(PYTHON), "-B", str(HERE / "sweep.py"), "report", folder]
                self.job("Checking all twelve trials…", lambda: run_tool(args),
                         lambda _: self.status.configure(text="Saved sweep-results.json in " + folder))

        self.button("Prepare two series", begin)
        self.line("After series 01, choose Resume a session and open 02. Select the parent folder to compare the completed series.")
        self.button("Compare completed series", summarize)
        self.button("Experiment guide", lambda: self.guide(HERE / "sweep.md"))
        self.button("Back", lambda: None if self.busy else self.setup())

    def client(self):
        if self.busy:
            return
        self.screen("Client logs and physical tests")
        self.line("Copy one Wii U session folder from the SD card to the PC. Keep the matching summary, frame and event files together. Do not select a decoder benchmark CSV.")

        def inspect():
            if self.busy:
                return
            source = filedialog.askopenfilename(title="Wii U session summary",
                                                filetypes=[("Stream summary", "*-summary.csv")])
            if not source:
                return
            out = Path(source).parent / ("local-report-" + uuid.uuid4().hex[:8] + ".html")
            args = [str(PYTHON), "-I", "-B", str(TOOLS / "inspect_logs.py"), source, "--html", str(out)]
            self.job("Reading session…", lambda: run_tool(args),
                     lambda _: self.status.configure(text="Saved local report " + str(out)))

        self.button("Create local HTML report", inspect)
        self.line("For optical measurements, film the PC and client at the same height. A display-to-display offset is different from button-to-screen latency.")
        self.button("Physical test guide", lambda: self.guide(BASE / "client-fixture/docs/physical-lab.md"))
        self.button("Open local timing and input targets", lambda: webbrowser.open(
            (BASE / "client-fixture/server/lab.html").as_uri()))
        self.button("Back", lambda: None if self.busy else self.setup())

    def guide(self, path):
        """Show instructions locally even without a Windows Markdown handler."""
        try:
            content = path.read_text(encoding="utf-8")
        except OSError as exc:
            messagebox.showerror("Instructions unavailable", str(exc))
            return
        window = tk.Toplevel(self.window)
        window.title(path.name)
        from tkinter.scrolledtext import ScrolledText
        body = ScrolledText(window, width=82, height=28, wrap="word", padx=18, pady=16, foreground="#15233c")
        body.pack(fill="both", expand=True)
        body.insert("1.0", content)
        body.configure(state="disabled")

    def sender(self):
        if self.busy:
            return
        self.screen("Inspect sender timing")
        self.line("Choose a completed WarpU trace with frames.csv, batches.csv and summary.csv. This measures software send calls on the PC.")
        self.line("No client latency, recovery or Wi-Fi performance can be inferred from these files alone.")
        self.button("Trace instructions", lambda: self.guide(BASE / "docs/warpu/telemetry.md"))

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
        self.button("Match frames with Wii U", self.paired)
        self.button("Network Lab · Replay 60 fps / 1392", self.network_replay)
        self.line("Optional offline simulation    /    20 Mbps, 32 packets, 1% random loss and periodic bursts. The model never touches your network.")
        self.button("Measure and simulate", lambda: analyze(True))
        self.button("Back", lambda: None if self.busy else self.setup())

    def network_replay(self):
        """Use the bundled receiver with the wired client defaults, never live sockets."""
        if self.busy:
            return
        folder = filedialog.askdirectory(title="Completed Home trace · 60 fps / 1392 · offline only")
        if not folder:
            return
        dest = Path(folder) / ("network-" + uuid.uuid4().hex[:8])
        args = [str(PYTHON), "-B", str(HERE / "network_lab.py"), folder, "--out", str(dest), "--replay"]

        def done(_):
            report = dest / "replay" / "index.html"
            self.status.configure(text=f"Simulated delivery · 10 profiles × 3 seeds. Saved {report}")
            webbrowser.open(report.resolve().as_uri())

        self.job("Replaying sender batches through the Wii U packet queue…", lambda: run_tool(args), done)

    def paired(self):
        """Use only the selected trace and the same session's three Wii U tables."""
        if self.busy:
            return
        self.screen("Match frames with Wii U")
        self.line("On Home, start with WARPU_SENDER_TRACE=1. Use a single paired Wii U.")
        self.line("On Wii U, enable Home feedback in Feature Lab and set SD logging to Per frame. "
                  "Play for 75 seconds, disconnect normally, then copy all three CSV files to this PC.")
        self.line("Choose the sender folder, then the Wii U file ending in -frames.csv. "
                  "This matches software events by trial and video frame. Physical display timing needs a camera.")

        def start():
            if self.busy:
                return
            folder = filedialog.askdirectory(title="Completed Home sender trace")
            if not folder:
                return
            client = filedialog.askopenfilename(title="Wii U per-frame log from the same session",
                                                filetypes=[("Wii U frames", "*-frames.csv")])
            if not client:
                return
            dest = Path(folder) / ("paired-" + uuid.uuid4().hex[:8] + ".json")
            args = [str(PYTHON), "-B", str(HERE / "paired_frames.py"), folder, client, "--out", str(dest)]

            def done(_):
                row = lab.read(dest)["all"]
                self.status.configure(text=f"{row['host_frames']} host frames, {row['submissions']} submissions, "
                                      f"{row['render_returns']} render returns. Saved {dest}")

            self.job("Matching frames and checking both captures…", lambda: run_tool(args), done)

        self.button("Import both captures", start)
        self.button("Read measurement guide", lambda: self.guide(HERE / "paired-frames.md"))
        self.button("Back", lambda: None if self.busy else self.sender())

    def decoder(self):
        if self.busy:
            return
        self.screen("Wii U decoder benchmark")
        self.line("01    /    PREPARE THE SD CARD")
        self.line("Test local hardware before streaming. Stage the 19 verified clips in a new folder. Copy only the decoder folder to a matching WarpU installation.")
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
        self.button("Read benchmark instructions", lambda: self.guide(HERE / "decoder-lab.md"))
        self.line("02    /    RUN ON THE CONSOLE")
        self.line("Turn Live off on Wii U. From Home, press Down, ZR, then Plus.\nPress Y for three runs of 52 cases. Import the three CSV files shown on screen.")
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
            if (self.root.parent / "sweep.json").exists() and self.root.name == "01":
                self.button("Continue to series 02", lambda: self.load(self.root.parent / "02"))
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

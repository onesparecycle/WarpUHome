// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

/// <summary>Start the local dashboard without installing packages or elevating privileges.</summary>
internal static class Launcher {
    [STAThread]
    static int Main(string[] args) {
        bool test = args.Length == 1 && args[0] == "--smoke";
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string script = Path.Combine(root, @"tools\warpu_lab\dashboard.py");
        try {
            var start = new ProcessStartInfo {
                FileName = test ? "python.exe" : "py.exe",
                Arguments = (test ? "" : "-3.13 ") + "-I -B \"" + script + "\"" + (test ? " --smoke" : ""),
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (Process app = Process.Start(start)) {
                app.WaitForExit();
                if (app.ExitCode == 0) return 0;
            }
        } catch (Exception ex) {
            Console.Error.WriteLine(ex.Message);
        }
        if (!test) MessageBox.Show("Extract the entire Lab archive and install Python 3.13 x64 with Tcl/Tk and the Python launcher for Windows.", "WarpU Lab");
        return 1;
    }
}

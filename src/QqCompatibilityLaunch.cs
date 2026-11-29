using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

internal static class QqCompatibilityLaunch
{
    private const string Feature = "CalculateNativeWinOcclusion";
    private const string FeatureSwitch = "--disable-features";

    internal static ProcessStartInfo Find(out string original, string preferredExecutable = null)
    {
        original = null;
        bool Matches(string file) => IsQq(file) && (preferredExecutable == null ||
            String.Equals(file, preferredExecutable, StringComparison.OrdinalIgnoreCase));
        var linkNames = new[] {
            Path.Combine("腾讯软件", "QQ", "QQ.lnk"), Path.Combine("QQ", "QQ.lnk"), "QQ.lnk"
        };
        foreach (var specialFolder in new[] {
            Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms,
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory
        })
        {
            var folder = Environment.GetFolderPath(specialFolder);
            if (String.IsNullOrEmpty(folder)) continue;
            foreach (var name in linkNames)
            {
                var link = Path.Combine(folder, name);
                if (!File.Exists(link)) continue;
                try
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                    dynamic shortcut = shell.CreateShortcut(link);
                    string target = shortcut.TargetPath, args = shortcut.Arguments, working = shortcut.WorkingDirectory;
                    if (Matches(target))
                    {
                        original = link;
                        return Prepare(target, working, args);
                    }
                }
                catch (COMException) { }
            }
        }
        if (preferredExecutable != null)
        {
            if (!IsQq(preferredExecutable)) return null;
            original = preferredExecutable;
            return Prepare(preferredExecutable);
        }
        foreach (var specialFolder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var folder = Environment.GetFolderPath(specialFolder);
            if (String.IsNullOrEmpty(folder)) continue;
            foreach (var product in new[] { "QQNT", "QQ" })
            {
                var path = Path.Combine(folder, "Tencent", product, "QQ.exe");
                if (Matches(path))
                {
                    original = path;
                    return Prepare(path);
                }
            }
        }
        return null;
    }

    internal static bool IsQq(string path)
    {
        if (String.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || !String.Equals(Path.GetFileName(path), "QQ.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(path)) return false;
        var vendor = FileVersionInfo.GetVersionInfo(path).CompanyName ?? "";
        return vendor.Contains("Tencent", StringComparison.OrdinalIgnoreCase) || vendor.Contains("腾讯", StringComparison.Ordinal);
    }

    internal static ProcessStartInfo Prepare(string executable, string workingDirectory = null, string arguments = null)
    {
        var start = new ProcessStartInfo(executable) {
            WorkingDirectory = Directory.Exists(workingDirectory) ? workingDirectory : Path.GetDirectoryName(executable),
            UseShellExecute = true
        };
        foreach (var argument in AddFeature(SplitArguments(arguments))) start.ArgumentList.Add(argument);
        return start;
    }

    internal sealed record ProcessInfo(int Pid, DateTime Started, string Executable, bool? HasParameter, int ParentPid);

    internal enum Readiness { Ready, NeedsRestart, Unverified }

    internal static Readiness Evaluate(ProcessInfo info, bool allowDefault)
    {
        if (info == null || !info.HasParameter.HasValue) return Readiness.Unverified;
        return info.HasParameter.Value || allowDefault ? Readiness.Ready : Readiness.NeedsRestart;
    }

    internal static ProcessInfo Inspect(Target target, ProcessInfo verifiedLaunch = null, Action<string> log = null)
    {
        if (!target.SameWindow()) return null;
        var info = Inspect(target.Pid, log);
        if (!target.SameWindow() || (info != null && info.Started != target.Start)) return null;
        if (info?.HasParameter != null) return info;
        // Reuse only an observed command line for the exact process generation.
        return verifiedLaunch != null && verifiedLaunch.Pid == target.Pid && verifiedLaunch.Started == target.Start
            ? verifiedLaunch : info;
    }

    internal static ProcessInfo Inspect(int pid, Action<string> log = null)
    {
        var timer = Stopwatch.StartNew();
        var stage = "process-identity";
        var result = "process-exited";
        ProcessInfo info = null;
        int error = 0;
        try
        {
            using var process = Process.GetProcessById(pid);
            var executable = process.MainModule?.FileName;
            if (process.SessionId != Target.Session || !IsQq(executable))
            {
                result = "process-mismatch";
                return null;
            }

            info = new ProcessInfo(pid, process.StartTime, executable, null, 0);
            stage = "wmi-service";
            dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true));
            dynamic wmi = locator.ConnectServer(".", @"root\cimv2");
            stage = "wmi-query";
            dynamic rows = wmi.ExecQuery("SELECT CommandLine, ParentProcessId FROM Win32_Process WHERE ProcessId=" + pid);
            result = "process-row-missing";
            foreach (dynamic row in rows)
            {
                stage = "wmi-properties";
                dynamic properties = row.Properties_;
                string command = properties.Item("CommandLine", 0).Value;
                if (process.HasExited) { result = "process-exited"; return null; }
                if (String.IsNullOrWhiteSpace(command)) { result = "command-line-unavailable"; return info; }
                bool hasParameter = HasFeature(SplitArguments(command).Skip(1));
                object parent = properties.Item("ParentProcessId", 0).Value;
                result = hasParameter ? "flag-present" : "flag-absent";
                return info with { HasParameter = hasParameter, ParentPid = Convert.ToInt32(parent) };
            }
        }
        catch (Exception ex) when (ex is COMException || ex is ArgumentException || ex is InvalidOperationException ||
            ex is System.ComponentModel.Win32Exception || ex is System.Security.SecurityException ||
            ex is UnauthorizedAccessException || ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            result = ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException ? "binding-failed" : "query-failed";
            error = ex.HResult;
        }
        finally
        {
            log?.Invoke("qq-compat-inspect pid=" + pid + " stage=" + stage + " result=" + result +
                " mono-ms=" + timer.ElapsedMilliseconds + (error == 0 ? "" : " hr=0x" + error.ToString("X8")));
        }
        return info;
    }

    internal static bool HasFeature(IEnumerable<string> arguments) => arguments
        .TakeWhile(a => a != "--")
        .Where(a => a.StartsWith(FeatureSwitch + "=", StringComparison.Ordinal))
        .SelectMany(a => a.Substring(FeatureSwitch.Length + 1).Split(','))
        .Contains(Feature, StringComparer.Ordinal);

    internal static string[] AddFeature(string[] original)
    {
        var output = new List<string>();
        var features = new List<string>();
        var prefix = FeatureSwitch + "=";
        int position = -1;
        int endOfSwitches = Array.IndexOf(original, "--");
        if (endOfSwitches < 0) endOfSwitches = original.Length;
        foreach (var arg in original.Take(endOfSwitches))
        {
            if (arg != FeatureSwitch && !arg.StartsWith(prefix, StringComparison.Ordinal))
            {
                output.Add(arg);
                continue;
            }
            if (position < 0) position = output.Count;
            if (arg != FeatureSwitch)
                foreach (var feature in arg.Substring(prefix.Length).Split(','))
                    if (feature.Length != 0 && !features.Contains(feature)) features.Add(feature);
        }
        if (!features.Contains(Feature)) features.Add(Feature);
        output.Insert(position < 0 ? output.Count : position, prefix + String.Join(",", features));
        output.AddRange(original.Skip(endOfSwitches));
        return output.ToArray();
    }

    internal static string[] SplitArguments(string value)
    {
        if (String.IsNullOrWhiteSpace(value)) return Array.Empty<string>();
        var argv = CommandLineToArgvW("QQ.exe " + value, out var count);
        if (argv == IntPtr.Zero) throw new InvalidOperationException("无法读取原 QQ 快捷方式的启动参数。");
        try
        {
            return Enumerable.Range(1, count - 1).Select(i =>
                Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))).ToArray();
        }
        finally { LocalFree(argv); }
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr value);
}
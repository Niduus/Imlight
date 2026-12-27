/*
 * Imlight
 * Copyright (C) 2026 Niduus
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Imlight.Setup;

if (args is ["--probe"]) {
    Console.WriteLine("BUILD_STDOUT");
    Console.Error.WriteLine("BUILD_STDERR");
    return 7;
}

static void Check(bool ok, string name) {
    if (!ok) {
        throw new InvalidOperationException(name);
    }
    Console.WriteLine("PASS " + name);
}

var progress = new BuildProgress();
Check(progress.Snapshot(TimeSpan.Zero).Button == "Preparing 0:00", "initial phase");
progress.Observe("Reusing: examined 140 files, 120 unchanged");
Check(progress.Snapshot(TimeSpan.FromSeconds(37)).Detail.Contains("140 files"), "reuse message");
Check(progress.Snapshot(TimeSpan.FromSeconds(92)).Button == "Reusing 1:32", "clock advances without output");
progress.Observe("Hashing: 13 / 20 source files.");
Check(progress.Snapshot(TimeSpan.FromSeconds(105)).Detail.Contains("13 / 20"), "hash counts");
progress.Observe("Compiling: starting .NET publish.");
progress.Observe("Imcodec.Types -> build/Imcodec.Types.dll");
progress.Observe("Imlight.CoreLib -> build/Imlight.CoreLib.dll");
Check(progress.Snapshot(TimeSpan.FromSeconds(150)).Detail.Contains("2 project outputs"), "real compiler output count");
progress.Observe(" ");
Check(progress.Snapshot(TimeSpan.Zero).Detail.Contains("Imlight.CoreLib.dll"), "empty lines ignored");
progress.Observe("Staging: compilation succeeded; preparing published server files.");
Check(progress.Snapshot(TimeSpan.FromSeconds(180)).Button == "Staging 3:00", "staging stage");

var saved = Console.Out;
using var capture = new StringWriter();
int code;
try {
    Console.SetOut(capture);
    var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No process path");
    string[] probe = Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
        ? [typeof(Program).Assembly.Location, "--probe"] : ["--probe"];
    code = await ProcessRunner.RunAsync(exe, probe, showProgress: true);
}
finally {
    Console.SetOut(saved);
}
Check(code == 7 && capture.ToString().Contains("BUILD_STDOUT") && capture.ToString().Contains("BUILD_STDERR"),
    "real child process forwards stdout/stderr and exit");

var temp = Path.Combine(Path.GetTempPath(), "manager-progress-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try {
    File.WriteAllText(Path.Combine(temp, "a.cs"), "hello");
    File.WriteAllText(Path.Combine(temp, "b.json"), "{}");
    var messages = new List<string>();
    var original = SourceParts.Hash(temp);
    Check(original == SourceParts.Hash(temp, messages.Add), "hash unchanged with progress reporting");
    Check(messages.Count >= 2 && messages[0].Contains("0 / 2") && messages[^1].Contains("2 / 2"), "hash progress bounds");
}
finally {
    Directory.Delete(temp, recursive: true);
}
return 0;

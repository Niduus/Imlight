using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;

// Independent child process: no ManagerWindow instance, server, sound, overlay, or visible window.
// Execute the actual startup memory-policy method, then the actual native Avalonia platform setup and one UI loop.
if (!OperatingSystem.IsWindows() || args.Length != 3 || (args[1] != "old" && args[1] != "fixed")
    || !long.TryParse(args[2], out var expectedMb) || (expectedMb != 0 && expectedMb != 2048))
    throw new ArgumentException("Windows only: <manager DLL> <old|fixed> <0|2048>");

var dll = Path.GetFullPath(args[0]);
var assemblyFolder = Path.GetDirectoryName(dll)!;
var resolver = new AssemblyDependencyResolver(dll);
var alc = AssemblyLoadContext.Default;
alc.Resolving += (_, name) => resolver.ResolveAssemblyToPath(name) is { } path ? alc.LoadFromAssemblyPath(path) : null;
alc.ResolvingUnmanagedDll += (_, name) => {
    var path = resolver.ResolveUnmanagedDllToPath(name);
    if (path is not null && NativeLibrary.TryLoad(path, out var resolved)) return resolved;
    var file = Path.Combine(assemblyFolder, name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll");
    return File.Exists(file) && NativeLibrary.TryLoad(file, out var handle) ? handle : IntPtr.Zero;
};

var asm = alc.LoadFromAssemblyPath(dll);
const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
var root = Path.Combine(AppContext.BaseDirectory, "native-startup-fixture-" + Guid.NewGuid().ToString("N"));
var config = Path.Combine(root, "Server", "Config", "Imlight.ini");
Directory.CreateDirectory(Path.GetDirectoryName(config)!);
try {
    // An already complete shipped configuration ensures ordinary FillFromShipped does not need to write it.
    using (var input = asm.GetManifestResourceStream("Imlight.Defaults.ini") ?? throw new Exception("missing config resource"))
    using (var reader = new StreamReader(input)) {
        var ini = reader.ReadToEnd();
        const string marker = "AhziaelLimitMB = 0";
        if (ini.Split(marker, StringSplitOptions.None).Length != 2) throw new Exception("unexpected memory default");
        File.WriteAllText(config, ini.Replace(marker, "AhziaelLimitMB = " + expectedMb, StringComparison.Ordinal), new UTF8Encoding(false));
    }

    var before = SHA256.HashData(File.ReadAllBytes(config));
    var policyName = args[1] == "old" ? "Imlight.Setup.ManagerWindow" : "Imlight.Setup.ManagerMemoryPolicy";
    var methodName = args[1] == "old" ? "ApplyAhziaelMemoryLimit" : "ApplyOnStartup";
    asm.GetType(policyName, true)!.GetMethod(methodName, Flags)!.Invoke(null, [root]);
    var applied = (long)asm.GetType("Imlight.CoreLib.Shared.Resources.MemoryLimit", true)!.GetProperty("LimitMb", Flags)!.GetValue(null)!;
    if (applied != expectedMb) throw new Exception($"expected configured {expectedMb} MB, got {applied}");
    if (!SHA256.HashData(File.ReadAllBytes(config)).AsSpan().SequenceEqual(before)) throw new Exception("config changed");
    Console.WriteLine($"PASS actual startup policy {applied} MB and unchanged fixture config");

    Exception? uiError = null;
    var invoked = false;
    var ui = new Thread(() => {
        try {
            var builder = asm.GetType("Imlight.Setup.ManagerApp", true)!.GetMethod("BuildApp", Flags)!.Invoke(null, null)!;
            builder.GetType().GetMethod("SetupWithoutStarting", Flags)!.Invoke(builder, null);
            var avalonia = alc.LoadFromAssemblyName(new AssemblyName("Avalonia.Base"));
            var dispatcher = avalonia.GetType("Avalonia.Threading.Dispatcher", true)!;
            var instance = dispatcher.GetProperty("UIThread", Flags)!.GetValue(null)!;
            var priority = avalonia.GetType("Avalonia.Threading.DispatcherPriority", true)!;
            var normal = priority.GetProperty("Normal", Flags)?.GetValue(null) ?? priority.GetField("Normal", Flags)!.GetValue(null)!;
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var post = dispatcher.GetMethod("Post", Flags, null, [typeof(Action), priority], null)!;
            post.Invoke(instance, [(Action)(() => { invoked = true; cancel.Cancel(); }), normal]);
            dispatcher.GetMethod("MainLoop", Flags, null, [typeof(CancellationToken)], null)!.Invoke(instance, [cancel.Token]);
            if (!invoked) throw new Exception("native dispatcher did not execute scheduled action");
        }
        catch (Exception ex) {
            uiError = ex;
        }
    });
    ui.SetApartmentState(ApartmentState.STA);
    ui.IsBackground = true;
    ui.Start();
    if (!ui.Join(TimeSpan.FromSeconds(12))) throw new Exception("native UI loop exceeded timeout");
    if (uiError is not null) {
        Console.Error.WriteLine(uiError);
        // A reproduced old failure is evidence, not a fixed pass.
        return 3;
    }
    Console.WriteLine("PASS actual native platform dispatcher ran and canceled its loop; no visible window created");
    return 0;
}
finally {
    var full = Path.GetFullPath(root);
    var parent = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!full.StartsWith(parent, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("native-startup-fixture-", StringComparison.Ordinal))
        throw new Exception("fixture escaped test directory");
    Directory.Delete(full, recursive: true);
}

using System.Reflection;
using System.Runtime.Loader;
using Illyaverse.Transfiguration;

internal static class StockProgressContracts
{
    // The profile selects which stock build is being inspected; metadata is read only, so the Linux
    // build can be checked on any host by naming its platform explicitly.
    internal static int Run(string installation, string? platform = null)
    {
        var linux = platform switch
        {
            null => !OperatingSystem.IsWindows(), "windows-x64" => false, "linux-x64" => true,
            _ => throw new ArgumentException("unknown platform")
        };
        var root = ClientAssemblyPath.Canonical(installation);
        Assembly? resolve(AssemblyLoadContext context, AssemblyName name)
        {
            if (name.Name is null || name.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var file = Path.Combine(root, name.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        }
        AssemblyLoadContext.Default.Resolving += resolve;
        try
        {
            var framework = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(root, "osu.Framework.dll"));
            var desktop = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(root, "osu!.dll"));
            ClientStartupProgress.VerifyContracts(desktop, framework, linux);
            var hooks = new List<(MethodBase Method, string Hook, bool Postfix)>();
            ClientStartupProgress.Install((method, hook, _, postfix) => hooks.Add((method, hook, postfix)));
            if (hooks.Count != 9 || hooks.Select(hook => hook.Method).Distinct().Count() != 9
                || hooks.Count(hook => hook.Postfix) != 6) throw new InvalidOperationException();
            foreach (var hook in hooks)
            {
                var callback = typeof(ClientStartupProgress).GetMethod(hook.Hook, BindingFlags.NonPublic | BindingFlags.Static)!;
                if (callback.ReturnType != typeof(void) || callback.GetParameters().Any(parameter => parameter.ParameterType.IsByRef))
                    throw new InvalidOperationException();
                Console.WriteLine("PASS observational stock contract " + hook.Method.DeclaringType!.FullName + "." + hook.Method.Name
                    + (hook.Postfix ? " successful-return postfix" : " entry prefix"));
            }
            Console.WriteLine($"PASS 9 {(linux ? "linux-x64" : "windows-x64")} startup progress contracts; metadata only, no original Main/GameHost/window/renderer/GPU/Realm/player data/network executed");
            return 0;
        }
        catch
        {
            Console.Error.WriteLine("FAIL stock_startup_progress_contract");
            return 1;
        }
        finally { AssemblyLoadContext.Default.Resolving -= resolve; }
    }
}

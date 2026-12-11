using System.Runtime.CompilerServices;
using CodeAtlas.Isolation;

namespace CodeAtlas.Cli.Tests;

internal static class TestLauncher
{
    /// <summary>Under the test host the current process is not the CLI, so isolated scans start the built Cli dll.</summary>
    [ModuleInitializer]
    internal static void Install() => CliApp.WorkerLauncherFactory = () => For(Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll"));

    internal static WorkerLauncher For(string cliDll) => new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", [cliDll]);
}

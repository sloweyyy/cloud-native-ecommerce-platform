using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;

/// <summary>
/// Ends the process with exit code 1 and a clear message after an unhandled exception. The build
/// adds this file to every web host (Directory.Build.targets), and it runs before Program.cs.
/// <para>
/// Without it, a host that is process 1 of a container never ends: .NET calls abort(), but Linux
/// ignores that signal for process 1. Then .NET handles the trap that follows again and again, and
/// uses a full CPU core.
/// </para>
/// </summary>
internal static class ExitOnFailure
{
    // Libraries whose messages hold no secret.
    private static readonly string[] SafeSources =
    [
        "AWSSDK.Core", "Microsoft.AspNetCore.Authentication.JwtBearer",
        "Microsoft.Extensions.Configuration.FileExtensions", "Ocelot"
    ];

    [ModuleInitializer]
    internal static void Register()
    {
        // A test or a tool that loads the host keeps its own behaviour.
        if (Assembly.GetEntryAssembly() != typeof(ExitOnFailure).Assembly) return;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Console.Error.WriteLine(Describe((Exception)args.ExceptionObject));
            Environment.Exit(1);
        };
    }

    /// <summary>
    /// The types, the place in our code and the stack. They hold no values. A message can hold a
    /// connection string or a part of a password, so only known messages are shown.
    /// </summary>
    internal static string Describe(Exception exception)
    {
        var chain = new List<Exception>();
        for (var current = exception; current is not null; current = current.InnerException)
            chain.Add(current);

        var causes = chain.Select(e => HasSafeMessage(e) ? $"{e.GetType().Name}: {e.Message}" : e.GetType().Name);
        // Only our own code has line numbers.
        var place = chain.AsEnumerable().Reverse()
            .SelectMany(e => new StackTrace(e, true).GetFrames())
            .FirstOrDefault(frame => frame.GetFileLineNumber() > 0);
        var where = place is null ? "" : $" in {Path.GetFileName(place.GetFileName())} line {place.GetFileLineNumber()}";

        return $"The service stops with exit code 1{where}. {string.Join(" <- ", causes)}{Environment.NewLine}{chain[^1].StackTrace}";
    }

    private static bool HasSafeMessage(Exception exception) =>
        exception is OptionsValidationException or IOException or UriFormatException or ArgumentNullException ||
        SafeSources.Contains(exception.Source);
}

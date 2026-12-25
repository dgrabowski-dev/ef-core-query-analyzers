using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace EfCoreQueryAnalyzers.Tests;

/// <summary>Runs an analyzer, and optionally its fix, over test code compiled against the EF Core stand-ins.</summary>
internal static class Verify<TAnalyzer, TFix>
    where TAnalyzer : DiagnosticAnalyzer, new()
    where TFix : CodeFixProvider, new()
{
    public const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;


        """;

    public static DiagnosticResult Diagnostic() => CSharpCodeFixVerifier<TAnalyzer, TFix, DefaultVerifier>.Diagnostic();

    /// <summary>Diagnostics are written in the code as {|EFQ001:…|}; code without markup must produce none.</summary>
    public static Task AnalyzerAsync(string source, params DiagnosticResult[] expected) => FixAsync(source, fixedSource: null, expected);

    public static Task FixAsync(string source, string? fixedSource, params DiagnosticResult[] expected) => FixAsync(source, fixedSource, codeActionTitle: null, expected);

    /// <summary>As FixAsync, and the light-bulb text must be <paramref name="codeActionTitle"/>.</summary>
    public static async Task FixAsync(string source, string? fixedSource, string? codeActionTitle, params DiagnosticResult[] expected)
    {
        var test = new CSharpCodeFixTest<TAnalyzer, TFix, DefaultVerifier>
        {
            TestCode = Usings + source,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        };
        test.TestState.Sources.Add(("EfCore.cs", EfCoreStandIns.Source));
        if (fixedSource is not null)
        {
            // A fixed source that spells out its own using directives is compared as written.
            test.FixedState.Sources.Add(fixedSource.StartsWith("using System;", StringComparison.Ordinal) ? fixedSource : Usings + fixedSource);
            test.FixedState.Sources.Add(("EfCore.cs", EfCoreStandIns.Source));
        }

        if (codeActionTitle is not null)
        {
            test.CodeActionVerifier = (action, verifier) => verifier.Equal(codeActionTitle, action.Title);
        }

        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Same code, without the EF Core stand-ins: no rule may fire.</summary>
    public static async Task WithoutEfCoreAsync(string source)
    {
        var test = new CSharpCodeFixTest<TAnalyzer, TFix, DefaultVerifier> { TestCode = Usings + source, ReferenceAssemblies = ReferenceAssemblies.Net.Net80 };
        await test.RunAsync(TestContext.Current.CancellationToken);
    }
}

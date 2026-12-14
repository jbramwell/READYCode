// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Diagnostics;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// The assembly squiggles and Errors panel rows: errors and warnings, each with its severity.
/// </summary>
public class AsmDiagnosticsTests
{
    #region Public Methods

    [Fact]
    public void Analyze_ReportsAnUnusedColonlessLabelAsAWarning_OnItsLine()
    {
        string source = "    lda #1\nRST";

        var diagnostic = Assert.Single(AsmDiagnostics.Analyze(source));

        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(source.IndexOf("RST", StringComparison.Ordinal), diagnostic.Offset);
        Assert.Equal(3, diagnostic.Length);
    }

    [Fact]
    public void Analyze_ReportsErrorsAndWarningsTogether_InLineOrder()
    {
        var diagnostics = AsmDiagnostics.Analyze("RST\n    lda #$100");

        Assert.Equal([DiagnosticSeverity.Warning, DiagnosticSeverity.Error], diagnostics.Select(d => d.Severity));
    }

    [Fact]
    public void Analyze_CleanSource_HasNoDiagnostics()
    {
        Assert.Empty(AsmDiagnostics.Analyze("LOOP lda #1\n    jmp LOOP"));
    }

    #endregion
}

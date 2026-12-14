// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using ReadyCode.Assembler;

namespace ReadyCode.Editor;

/// <summary>
/// Highlights the label at the start of a line: a colon-terminated one ("LOOP:" in "LOOP: LDA $00"),
/// or one in column 1 without a colon ("LOOP" in "LOOP LDA $00", or "DONE" on its own line), the
/// 64tass / ACME / DASM convention. Uses <see cref="AsmLineParser.TryMatchLabel"/>, the same rules
/// the assembler uses, so a column-1 mnemonic ("RTS") or constant ("SCREEN = $0400") isn't
/// highlighted as a label.
/// </summary>
public class AsmLabelColorizer : DocumentColorizingTransformer
{
    #region Public Properties

    /// <summary>
    /// Gets or sets the brush used to draw a label and its trailing colon.
    /// </summary>
    public Brush LabelBrush { get; set; } = Brushes.DarkCyan;

    #endregion

    #region Public Methods

    /// <summary>
    /// Colorizes a leading label on the given line, if one is present.
    /// </summary>
    /// <param name="line">The document line to colorize.</param>
    protected override void ColorizeLine(DocumentLine line)
    {
        string text = CurrentContext.Document.GetText(line);
        int commentIndex = AsmLineParser.FindCommentStart(text);
        if (commentIndex >= 0) text = text[..commentIndex];
        if (!AsmLineParser.TryMatchLabel(text, out int nameStart, out int nameLength, out bool hasColon)) return;

        int start = line.Offset + nameStart;
        int end = start + nameLength + (hasColon ? 1 : 0); // include a trailing colon
        ChangeLinePart(start, end, e => e.TextRunProperties.SetForegroundBrush(LabelBrush));
    }

    #endregion
}

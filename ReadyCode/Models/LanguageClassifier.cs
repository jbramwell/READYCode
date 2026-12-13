// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;

namespace ReadyCode.Models;

/// <summary>
/// Classifies a file by its extension into the <see cref="EditorLanguage"/> the editor should
/// use for it. Independent of <see cref="FileClassifier"/>, which classifies C64/C64U file
/// semantics (runnability, transfer, icons) rather than in-editor language behavior.
/// </summary>
public static class LanguageClassifier
{
    /// <summary>
    /// Classifies a file by its name or path's extension: ".asm"/".s" is assembly, ".md" and
    /// ".markdown" are plain text, and anything else (including no extension, e.g. a blank
    /// untitled tab, and ".txt", which READYCode exports BASIC listings as) is BASIC.
    /// </summary>
    public static EditorLanguage Classify(string nameOrPath) =>
        Path.GetExtension(nameOrPath).ToLowerInvariant() switch
        {
            ".asm" or ".s" => EditorLanguage.Asm,
            ".md" or ".markdown" => EditorLanguage.PlainText,
            _ => EditorLanguage.Basic,
        };
}

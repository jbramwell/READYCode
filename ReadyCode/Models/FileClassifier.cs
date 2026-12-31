// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using ReadyCode.Tokenizer;

namespace ReadyCode.Models;

/// <summary>
/// Classifies a file or folder by its extension into a <see cref="C64UFileKind"/>. Shared by the
/// local Folder Explorer (<see cref="FileTreeItem"/>) and the C64 Ultimate FTP Explorer
/// (<see cref="C64UFileItem"/>), which previously each carried their own copy of this switch.
/// </summary>
public static class FileClassifier
{
    /// <summary>
    /// Classifies a folder, or a file by its extension.
    /// </summary>
    /// <param name="nameOrPath">The file or folder's name or full path.</param>
    /// <param name="isFolder">Whether the entry is a folder.</param>
    /// <param name="readPrgBytes">
    /// For a ".prg" file, a callback that returns its raw bytes so they can be sniffed with
    /// <see cref="PrgConverter.IsBasicProgram"/> to distinguish <see cref="C64UFileKind.Prg"/>
    /// (BASIC) from <see cref="C64UFileKind.Ml"/> (machine language). If the callback is null or
    /// throws, ".prg" is classified as <see cref="C64UFileKind.Prg"/> - e.g. for remote entries
    /// whose content hasn't been downloaded yet, or a local file that can't be read.
    /// </param>
    public static C64UFileKind Classify(string nameOrPath, bool isFolder, Func<byte[]>? readPrgBytes = null)
    {
        if (isFolder) return C64UFileKind.Folder;

        switch (Path.GetExtension(nameOrPath).ToLowerInvariant())
        {
            case ".bas": return C64UFileKind.Bas;
            case ".asm":
            case ".s": return C64UFileKind.Asm;
            case ".d64": return C64UFileKind.D64;
            case ".d81": return C64UFileKind.D81;
            case ".prg":
                if (readPrgBytes == null) return C64UFileKind.Prg;
                try
                {
                    byte[] bytes = readPrgBytes();

                    // An empty file (e.g. a brand-new blank .prg from "New File...") has no
                    // machine code to speak of - IsBasicProgram would call it "Ml" purely because
                    // it's too short to validate as a BASIC line chain, which is misleading.
                    if (bytes.Length == 0) return C64UFileKind.Prg;

                    return new PrgConverter().IsBasicProgram(bytes) ? C64UFileKind.Prg : C64UFileKind.Ml;
                }
                catch
                {
                    return C64UFileKind.Prg;
                }
            default: return C64UFileKind.Other;
        }
    }

    /// <summary>
    /// Gets whether this kind is a disk image format (.d64 or .d81) that can be browsed in
    /// place, mounted to a drive, or authored.
    /// </summary>
    public static bool IsDiskImageKind(this C64UFileKind kind) => kind is C64UFileKind.D64 or C64UFileKind.D81;

    /// <summary>
    /// Gets whether a file is a disk image in a format READYCode can't look inside or add files to,
    /// such as .d71 or .g64.
    /// </summary>
    /// <param name="name">The file's name or path.</param>
    public static bool IsUnsupportedDiskImage(string name)
        => Path.GetExtension(name).ToLowerInvariant() is ".d71" or ".d80" or ".d82" or ".g64" or ".g71" or ".dnp";

    /// <summary>
    /// Splits the path of a file inside a disk image, such as "/USB1/game.d64!INTRO", into the image's
    /// path and the file's name. The name is null if the path isn't inside a disk image: an ordinary
    /// file can have "!" in its name too.
    /// </summary>
    /// <param name="path">The path to split.</param>
    public static (string Path, string? EntryName) SplitDiskImagePath(string path)
    {
        for (int i = path.IndexOf('!'); i >= 0; i = path.IndexOf('!', i + 1))
        {
            if (Classify(path[..i], isFolder: false).IsDiskImageKind()) return (path[..i], path[(i + 1)..]);
        }
        return (path, null);
    }

    /// <summary>
    /// Gets whether this kind can be opened for viewing/editing in some form - as text
    /// (Bas/Asm), detokenized BASIC (Prg), or a raw hex byte grid (Ml, and any other
    /// unrecognized file, since hex viewing works for arbitrary bytes). Distinct from a file
    /// item's <c>IsRunnable</c>, which additionally means "can be sent to run/load on a
    /// C64/C64U" - Ml is openable but not runnable.
    /// </summary>
    public static bool IsOpenableKind(this C64UFileKind kind) =>
        kind is C64UFileKind.Bas or C64UFileKind.Prg or C64UFileKind.Ml or C64UFileKind.Asm or C64UFileKind.Other;
}

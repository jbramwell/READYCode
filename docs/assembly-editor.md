# The Assembly Editor

READYCode also supports writing 6502 assembly language directly, for programs that need more speed or control than BASIC allows. This page covers the assembly-specific editing features and what the built-in assembler produces.

## Creating an assembly file

Use **File > New > Assembly File** (Ctrl+Alt+N) to start a new `.asm` file. Assembly files are edited as plain text, unlike BASIC's tokenized `.prg` format, so the usual text-editing conventions apply: case matters, and there is no automatic line numbering.

## Auto-indent

When enabled (**Preferences > Settings... > Assembly > Formatting**), pressing Enter cleans up the line you just finished, then carries that forward to the new line:

- A bare mnemonic line (not preceded by a label), even one typed at column 1 in the wrong case like `lda #25`, is re-indented to the Mnemonic indent column with its mnemonic upper-cased (e.g. becoming `LDA #25` at the configured indent). The new line is then indented to match, so a routine's instructions line up automatically as you type.
- Any line with an inline `;` comment - a mnemonic line, a label, a directive, whatever precedes it - has that comment realigned to the Comment alignment column.

A whole-line comment (nothing before the `;`), a label-only line, or a blank line is left untouched.

**Edit > Format Code** (Ctrl+K, Ctrl+F) applies these same two rules to the whole file at once, rather than only as you type - handy for cleaning up a file (such as one pasted in from elsewhere) that wasn't written to the configured indent/alignment columns to begin with. It also moves whole-line comments and an origin directive (`.org` or `* =`) to column 1, regardless of how they were indented in source. It replaces Edit menu's Minify/Prettify/Renumber Code entries (BASIC-only commands) while an assembly file is active.

## Syntax highlighting

Mnemonics, numeric literals, labels, and `;` comments are each highlighted separately, making the structure of a routine easy to follow.

![A BASIC listing with REM comments rendered as PETSCII graphics](../images/READYCode-Bouncing-Ball-Assembly.png)

## Supported instructions and directives

The built-in assembler supports the full standard 6502 instruction set, all 56 official mnemonics, with every legal addressing mode for each one: immediate, zero page (with X or Y indexing), absolute (with X or Y indexing), indirect, indexed indirect, indirect indexed, accumulator, relative, and implied. `ASL`, `LSR`, `ROL`, and `ROR` also accept being written with no operand at all (e.g. plain `ASL` rather than `ASL A`), a common convention in sources ported from other assemblers - it's treated as shorthand for the accumulator form.

A hex literal's digit count controls addressing mode as well as value: `$F0` (two digits) assembles to zero page addressing when the instruction supports it, while `$00F0` (four digits) forces absolute addressing even though the value is small enough to fit in zero page - useful when an operand needs to keep a specific instruction length or you simply want to be explicit about it.

To choose the size whatever the operand is, including a label or constant, put an address size override just before it. Both 64tass and ca65 spellings work, in upper or lower case:

| Override | Effect | Example |
| --- | --- | --- |
| `@w` or `a:` | Absolute (16-bit), even for a value below `$100` | `sta @w MSGPTR`, `sta a:MSGPTR` |
| `@b` or `z:` | Zero page (8-bit). The value must fit in `$00`-`$FF` | `lda @b $10,x`, `lda z:$10` |
| `@l` | 24-bit. Always an error, since the 6502 has no 24-bit addressing | |

The assembler reports an error if the instruction has no form of that size (for example `jmp @b $10`, or `lda @b $10,y`, since only `LDX` and `STX` have zero page,Y), or if the override is used with an immediate, accumulator, indirect or branch operand. Without an override, the assembler chooses as described above. A label used with `@b` must have an address of `$FF` or less.

A small set of directives is supported:

- `.org` (or `* = value`, an accepted alias for sources ported from other assemblers) sets the address of the code that follows. The first one must come before any code, and can be calculated from numbers and constants, but not labels. Later ones move to another address; see [Placing code at several addresses](#placing-code-at-several-addresses).
- `.byte` / `.text` embeds bytes: numbers, quoted strings, constants, labels, and [expressions](#expressions). A symbol's value must fit in a byte; `<NAME` and `>NAME` take the low and high byte of a 16-bit value such as an address.
- `.text "HELLO",0` and `.null "HELLO"` embed strings. Both take the same comma-separated list as `.byte`; `.null` adds a 0 byte at the end, for zero-terminated strings. Characters are converted to PETSCII exactly as in a BASIC string literal, so a string assembles to the same bytes it would in `PRINT "..."`. A comma or `;` inside the quotes is part of the string. There are no escape sequences: write a quote character as `34`, as in `.text 34,"HI",34`. A character with no PETSCII equivalent is an error.
- `format("text %d", value)` in a `.byte`, `.text` or `.null` list writes numbers into text. It's mostly used for a program's own BASIC line, as in `.null $9e, format("%d", start)`. Use `%d` for decimal, `%x` or `%X` for hex, `%b` for binary, and `%%` for a percent sign. A width can come first: `%5d` pads with spaces, `%05d` with zeros, and `%-5d` puts the spaces after the number.
- `.word` embeds 16-bit values, which can also be [expressions](#expressions), each low byte first.
- A label on a `.byte`, `.text` or `.word` line, such as `WIDTH: .byte 40`, names the address where the data starts, just like a label on an instruction. Values out of range (`.byte` 0-255, `.word` 0-65535) are errors.
- `.fill count` embeds `count` zero bytes, for buffers and variables, and `.fill count, value` repeats another byte. Both can be [expressions](#expressions), so `.fill $1100-*` pads up to `$1100`. The count can only use constants, `*`, and labels from earlier in the file.
- `.if`, `.elsif`, `.else` and `.endif` choose which code to assemble; see [Conditional assembly](#conditional-assembly).
- `.weak` and `.endweak` surround default definitions; see [Default definitions](#default-definitions).
- `.include "file"` assembles another file at that point; see [Including other files](#including-other-files).
- `.binary "file"` embeds a file's bytes, such as sprites, a character set or a SID tune. `.binary "font.prg", 2` skips the first 2 bytes (a `.prg` file's load address), and `.binary "font.prg", 2, 512` also uses at most 512 of the rest. The path works as it does for `.include`.
- `NAME = value` (or `.label NAME = value`, an accepted alias for sources ported from KickAssembler) declares a named constant.
- `.encoding "mode"` sets how quoted strings in `.byte` / `.text` are converted to bytes, from that point in the file onward until the next `.encoding` directive. Supported modes: `ascii` (the default - the same conversion as BASIC string literals), `petscii_upper` / `petscii_mixed` (PETSCII codes, matching the C64's uppercase-only or upper/lowercase charset), and `screencode_upper` / `screencode_mixed` (the equivalent screen codes, for POKEing text directly into screen memory).

There is no macro support.

### Including other files

`.include "music.asm"` assembles another source file at that point, exactly as if its lines had been typed there, so labels and constants are shared in both directions. The path is relative to the folder of the file containing the `.include`, so save a new file before including others from it. Included files can include more files, but not themselves.

- **Unsaved edits count.** If the included file is open in another tab, READYCode uses what's in the tab.
- **Assemble the main file.** Run and Load always work on the file in the active tab, and a file meant to be included often won't assemble alone, because it uses labels from the main one.
- **Keep the main file open** while you edit a file it includes. The editor then checks the included file as part of the whole program. Without the main file open, labels defined there are reported as undefined.
- **Problems in an included file** are underlined on the main file's `.include` line. The Errors panel shows the file and line of each one; double-click it to go there.
- **Go to Definition** opens the included file when that's where a label or constant is defined. The Symbols panel lists only the active file's own lines.

Blocks such as `.if` must end in the same file they start in. A file on a network share can only be included by a file on the same share, and files on the C64 Ultimate or inside a disk image can't include others.

### Placing code at several addresses

Use `* =` again to put the code or data after it somewhere else:

```
        * = $0801
        ; code
        * = $2000
sprites .binary "sprites.bin"
```

A later `* =` can use anything already defined above it, including labels and `*` itself. `* = *+3` leaves room for 3 bytes, and `* = (*+63) & $ffc0` moves to the next multiple of 64.

A `.prg` is one block of memory, so it runs from the lowest address used to the highest, with zeros in the gaps. Widely spaced addresses therefore make a large file. If two blocks overlap, the later one in the source wins and the editor shows a warning. Run starts the program at its first code or data in the source.

### Conditional assembly

The lines between `.if` and `.endif` are assembled only if the condition is true (anything but 0). `.elsif` and `.else` give alternatives, and blocks can be nested:

```
DEBUG = 1

.if DEBUG != 0
        inc $d020
.else
        nop
.endif
```

Code that isn't chosen is ignored completely: it produces no bytes, labels or errors. A condition is an [expression](#expressions) that can use numbers and constants, including constants defined later in the file, but not labels or `*`. `.fi` is accepted as another name for `.endif`.

### Default definitions

A constant or label defined between `.weak` and `.endweak` is a default. If the file also defines the same name anywhere outside a `.weak` block, that definition is used instead of causing a duplicate error:

```
.weak
VOLUME = 15
.endweak
```

### Expressions

Anywhere a number is expected, you can write a calculation instead: `lda #WIDTH*2`, `sta SCREEN+40*12,x`, `.word table+(3*2)`, `SIZE = end-start`. The operators and their precedence are the same as in 64tass. From first to last applied:

| Operators | Meaning |
| --- | --- |
| `**` | Power |
| `-` `+` `~` `!` before a value | Negative, positive, bitwise NOT, logical NOT |
| `*` `/` `%` | Multiply, divide (rounding down), remainder |
| `+` `-` | Add, subtract |
| `<<` `>>` | Shift left, shift right |
| `&`, then `^`, then `\|` | Bitwise AND, exclusive OR, OR |
| `==` `!=` `<` `>` `<=` `>=` | Comparisons, giving 1 or 0 (`<>` also means `!=`) |
| `&&`, then `\|\|` | Logical AND, OR |
| `<` `>` at the start | Low byte, high byte of everything after it |

Parentheses override the order. In an instruction, parentheses around the whole address still mean indirect addressing, so `lda (PTR+2),y` is indirect and `lda (A1+1)*2` isn't.

An address calculated only from numbers and constants uses zero page if it fits and the instruction allows it. One that uses a label or `*` is always absolute, even if the result is small, unless you add `@b`. (64tass would choose zero page for something like `lda end-start`.) Immediate values can be negative, down to `lda #-128`.

## Labels and constants

Labels are declared with a trailing colon (`label:`) and are case-sensitive, along with constants. As in 64tass, ACME and DASM, the colon is optional for a label that starts in column 1: `LOOP lda #1` and `LOOP: lda #1` mean the same, and `DONE` alone on a line labels the address there. A word in column 1 isn't a label when it's a 6502 mnemonic (`RTS` in column 1 is an instruction) or when `=` follows it (`SCREEN = $0400` declares a constant), and an indented word is only a label if it has a colon. `A`, `X` and `Y` are register names, so they can't be used as labels. Symbol expressions like `msgptr+1` are supported when referencing a label or constant with an offset, in instruction operands and in `.byte` / `.word` data alike. The offset can be written in any number format (`msgptr+$10`, `table-%10`) or be any other [expression](#expressions). Assembly happens in two passes, so labels can be referenced before they are declared later in the file.

Short branches don't need a named label. As in 64tass, a line can start with `+` or `-` as an anonymous label, which can be reused as often as you like. `bne +` branches to the next `+` line, and `bne ++` to the one after that; `bne -` branches back to the nearest `-` line, and `bne --` to the one before it:

```
        ldx #2
-       lda flags,x
        beq +
        jsr update
+       dex
        bpl -
```

Put the reference in parentheses to add an offset, as in `lda (+)+1`. Anonymous labels aren't listed in the Symbols panel.

A label or constant whose name starts with `_` belongs to the ordinary label above it, so each routine can have its own `_loop` or `_done`:

```
clear   ldx #0
_loop   sta $0400,x
        inx
        bne _loop
        rts
wait    ldx #50
_loop   dex
        bne _loop
        rts
```

Constants and anonymous labels don't start a new group. When a name is used in more than one routine, the Symbols panel shows which is which, as `clear._loop` and `wait._loop`. That longer form can't be written in the source. A `_name` that's defined only once in the program can be used from anywhere, which 64tass doesn't allow.

Because a mistyped mnemonic in column 1 (`RST` for `RTS`) becomes a label, the editor warns about any three-letter label written without a colon that nothing refers to. The warning appears as a yellow squiggle and in the Errors panel's **Warnings**, and doesn't stop the program assembling. Labels with a colon aren't warned about, since an unused one such as an entry point is usually deliberate.

`<` takes the low byte of a value and `>` the high byte, in instruction operands (`lda #<MSG`, `ldx #>MSG`, `lda (<PTR),y`) and in `.byte` / `.word` data. The operator applies to the whole expression after it: `>START+3` is the high byte of `START+3`, and `>(START+3)` means the same. The result is always below `$100`, so `lda <$C095` uses zero page; an operand that names a label stays absolute, as label operands always do.

A constant's value is usually a plain number, and like labels, constants can be declared anywhere in the file regardless of where they're used. A constant's value can also be an [expression](#expressions) using `*` (the current address at that point in the file), labels and other constants, such as `size = * - start` to compute a data block's byte count. Those can be defined later in the file too, as long as two constants don't depend on each other.

`*` can also be used as an ordinary operand, standing for the address of the instruction or `.word` entry it appears on - `JMP *` (jump to itself) is a common way to halt.

## What assembling produces

How a program is packaged depends on whether the source uses `.org`, and on the **Output** setting in **Preferences > Settings... > Assembly > Assembler**:

- **Without `.org`**, and with Output set to **Auto** (the default): READYCode produces a complete, directly runnable `.prg`. It automatically prepends a tiny one-line BASIC loader stub (`10 SYS 2062`) ahead of your machine code, so the result can be loaded and run immediately without writing your own loader.
- **Without `.org`**, and with Output set to **Standalone**: READYCode writes a standard two-byte load-address header using the configured **Default origin address** instead, and does not add the BASIC stub.
- **With `.org`**: READYCode always writes a two-byte load-address header at that address and never adds the BASIC stub, regardless of the Output setting - an explicit `.org` always wins.

Run starts a program that has a BASIC line at `$0801`, whether READYCode added it or it's in your source, with `RUN`. It starts any other by typing `SYS` and the address for you.

Standalone/raw output is the typical choice for code that needs to load at a specific address, such as sprite or character data, or a program meant to be called from elsewhere rather than run directly.

## Disassembling machine code

Right-click a machine-language `.ml` file in either Explorer tree and choose **Disassemble file** to open it as a read-only, address-annotated 6502 disassembly instead of raw bytes. If the file starts with a small BASIC loader stub (a common pattern for making machine code auto-runnable), READYCode detects it and starts the disassembly at the real machine-code origin rather than the stub. Disassembly tabs are read-only - editing, linting, and keyword completion are all disabled - and use the same mnemonic highlighting as a normal assembly file.

To disassemble memory from a running C64 Ultimate or VICE instance instead of a file on disk, see [Disassembling live memory](c64-ultimate-and-vice.md#disassembling-live-memory).

## Diagnostics

The editor runs the real assembler in the background as you type and reports any problem as a squiggle underline: duplicate labels or constants, undefined labels, invalid addressing modes, branches that are out of range, operand overflow, and malformed `.org` usage among them. Hover over a squiggle to see the specific error.

## The Symbols panel

In the secondary side bar on the right, the Symbols panel (the **{x}** tab on the right activity bar, or Ctrl+Alt+V) lists every label and constant in the active assembly file, with occurrence counts. Click an occurrence to jump straight to it. This is the assembly-language counterpart to the Variables panel shown for BASIC files.

## Hover tooltips

Hovering over a mnemonic shows a short description and the addressing modes it supports. Hovering over a line flagged by a diagnostic shows the specific error instead.

## The ASM Mnemonics panel

A reference panel, available from the right activity bar, listing every supported mnemonic with a description, the assembly-language counterpart to the BASIC Keywords panel.

## Code folding

Runs of two or more consecutive full-line `;` comments can be collapsed to reduce clutter. Folding can be turned off in **Preferences > Settings... > Assembly > Code Analysis**.

## Code Statistics

![The Code Statistics dialog](../images/READYCode-Code-Statistics-Assembly.png)

**View > Code Statistics** opens a dialog showing character, word, and line counts for the active document, along with the assembled byte count.

---

[Back to Documentation Home](README.md)

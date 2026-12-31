// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;

namespace ReadyCode.Assembler;

/// <summary>
/// Looks up the value of a symbol named in an <see cref="AsmExpression"/>.
/// </summary>
/// <param name="name">The symbol's name, or "*" for the current address.</param>
/// <param name="value">The symbol's value.</param>
/// <param name="error">Why the symbol has no value, when this returns false.</param>
/// <returns>Whether the symbol has a value.</returns>
public delegate bool AsmSymbolResolver(string name, out int value, out string? error);

/// <summary>
/// An arithmetic or logical expression, following 64tass's operators and precedence. From loosest to tightest: "&lt;"/"&gt;" (low/high byte) at
/// the start of an expression, "||", "&amp;&amp;", comparisons, "|", "^", "&amp;", shifts, "+"/"-",
/// "*"/"/"/"%", unary "-", "+", "~" and "!", and "**". Unlike in C, the bitwise operators bind
/// tighter than comparisons, so "FLAGS &amp; 1 == 1" tests the bit. A comparison is 1 if true and 0
/// if false.
/// </summary>
public sealed class AsmExpression
{
    #region Private Fields

    // Longest first, so "<<" is never read as "<" twice.
    private static readonly (string Text, int Precedence)[] _binaryOperators =
    [
        ("||", 1), ("&&", 2),
        ("==", 3), ("!=", 3), ("<>", 3), ("<=", 3), (">=", 3),
        ("<<", 7), (">>", 7), ("**", _powerPrecedence),
        ("<", 3), (">", 3),
        ("|", 4), ("^", 5), ("&", 6),
        ("+", 8), ("-", 8),
        ("*", 9), ("/", 9), ("%", 9),
    ];

    private const int _powerPrecedence = 10;

    // Bounds how deeply parsing and evaluation can recurse, so that no input can overflow the
    // stack - the editor assembles whatever has been typed so far.
    private const int _maxNodes = 500;

    private readonly Node _root;

    #endregion

    #region Constructors

    private AsmExpression(string text, Node root)
    {
        Text = text;
        _root = root;
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets the expression as written in the source.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Gets the name of every symbol the expression refers to, in order, including "*".
    /// </summary>
    public IEnumerable<string> SymbolNames => EnumerateSymbols(_root);

    #endregion

    #region Public Methods

    /// <summary>
    /// Parses an expression.
    /// </summary>
    /// <param name="text">The expression's source text.</param>
    /// <param name="expression">The parsed expression, or null if it is malformed.</param>
    /// <param name="error">What is wrong with the text, when this returns false.</param>
    /// <returns>Whether the text is a valid expression.</returns>
    public static bool TryParse(string text, out AsmExpression? expression, out string? error)
    {
        text = text.Trim();
        var parser = new Parser(text);
        Node? root = parser.ParseAll();

        error = parser.Error;
        expression = root != null ? new AsmExpression(text, root) : null;
        return expression != null;
    }

    /// <summary>
    /// Works out the expression's value.
    /// </summary>
    /// <param name="resolver">Supplies the value of each symbol.</param>
    /// <param name="value">The expression's value.</param>
    /// <param name="error">Why it has no value, when this returns false.</param>
    /// <returns>Whether the expression has a value.</returns>
    public bool TryEvaluate(AsmSymbolResolver resolver, out long value, out string? error)
    {
        try
        {
            return TryEvaluate(_root, resolver, out value, out error);
        }
        catch (OverflowException)
        {
            value = 0;
            error = $"The value of \"{Text}\" is too large.";
            return false;
        }
    }

    /// <summary>
    /// Works out the expression's value, which must fit in 32 bits.
    /// </summary>
    /// <param name="resolver">Supplies the value of each symbol.</param>
    /// <param name="value">The expression's value.</param>
    /// <param name="error">Why it has no value, when this returns false.</param>
    /// <returns>Whether the expression has a value.</returns>
    public bool TryEvaluate(AsmSymbolResolver resolver, out int value, out string? error)
    {
        value = 0;
        if (!TryEvaluate(resolver, out long whole, out error)) return false;
        if (whole is < int.MinValue or > int.MaxValue)
        {
            error = $"The value of \"{Text}\" is too large.";
            return false;
        }

        value = (int)whole;
        return true;
    }

    /// <summary>
    /// Returns a copy of the expression with its symbols renamed.
    /// </summary>
    /// <param name="rename">Returns the new name for each symbol name.</param>
    public AsmExpression RenameSymbols(Func<string, string> rename) => new(Text, Rename(_root, rename));

    #endregion

    #region Private Methods

    private static IEnumerable<string> EnumerateSymbols(Node node) => node switch
    {
        SymbolNode symbol => [symbol.Name],
        UnaryNode unary => EnumerateSymbols(unary.Operand),
        BinaryNode binary => EnumerateSymbols(binary.Left).Concat(EnumerateSymbols(binary.Right)),
        _ => [],
    };

    private static Node Rename(Node node, Func<string, string> rename) => node switch
    {
        SymbolNode symbol => new SymbolNode(rename(symbol.Name)),
        UnaryNode unary => unary with { Operand = Rename(unary.Operand, rename) },
        BinaryNode binary => binary with { Left = Rename(binary.Left, rename), Right = Rename(binary.Right, rename) },
        _ => node,
    };

    private static bool TryEvaluate(Node node, AsmSymbolResolver resolver, out long value, out string? error)
    {
        value = 0;
        error = null;

        switch (node)
        {
            case NumberNode number:
                value = number.Value;
                return true;

            case SymbolNode symbol:
                bool found = resolver(symbol.Name, out int symbolValue, out error);
                value = symbolValue;
                return found;

            case UnaryNode unary:
                if (!TryEvaluate(unary.Operand, resolver, out long operand, out error)) return false;
                value = unary.Operator switch
                {
                    '-' => checked(-operand),
                    '~' => ~operand,
                    '!' => operand == 0 ? 1 : 0,
                    '<' => operand & 0xFF,
                    '>' => (operand >> 8) & 0xFF,
                    _ => operand,
                };
                return true;

            case BinaryNode binary:
                if (!TryEvaluate(binary.Left, resolver, out long left, out error)) return false;

                // As in 64tass, "&&" and "||" give the operand that decided the result.
                if ((binary.Operator == "&&" && left == 0) || (binary.Operator == "||" && left != 0))
                {
                    value = left;
                    return true;
                }

                return TryEvaluate(binary.Right, resolver, out long right, out error)
                    && TryApply(binary.Operator, left, right, out value, out error);

            default:
                return false;
        }
    }

    private static bool TryApply(string op, long left, long right, out long value, out string? error)
    {
        value = 0;
        error = null;

        if (op is "/" or "%" && right == 0)
        {
            error = "Division by zero.";
            return false;
        }
        if (op is "<<" or ">>" or "**" && right < 0)
        {
            error = $"The value after \"{op}\" can't be negative.";
            return false;
        }

        value = op switch
        {
            "&&" or "||" => right,
            "==" => left == right ? 1 : 0,
            "!=" or "<>" => left != right ? 1 : 0,
            "<" => left < right ? 1 : 0,
            ">" => left > right ? 1 : 0,
            "<=" => left <= right ? 1 : 0,
            ">=" => left >= right ? 1 : 0,
            "|" => left | right,
            "^" => left ^ right,
            "&" => left & right,
            "<<" => left == 0 ? 0 : checked(left * Power(2, right)),
            ">>" => left >> (int)Math.Min(right, 63),
            "+" => checked(left + right),
            "-" => checked(left - right),
            "*" => checked(left * right),
            "/" => FloorDivide(left, right),
            "%" => checked(left - FloorDivide(left, right) * right),
            _ => Power(left, right),
        };
        return true;
    }

    // 64tass rounds down rather than toward zero: -7/2 is -4, and -7%4 is 1.
    private static long FloorDivide(long left, long right)
    {
        long quotient = checked(left / right);
        return left % right != 0 && (left < 0) != (right < 0) ? quotient - 1 : quotient;
    }

    private static long Power(long value, long exponent)
    {
        if (value is 0 or 1) return exponent == 0 ? 1 : value;
        if (value == -1) return exponent % 2 == 0 ? 1 : -1;

        // Anything else overflows within 64 steps, so a huge exponent can't make this slow.
        long result = 1;
        for (long i = 0; i < exponent; i++) result = checked(result * value);
        return result;
    }

    #endregion

    #region Private Types

    private abstract record Node;

    private sealed record NumberNode(long Value) : Node;

    private sealed record SymbolNode(string Name) : Node;

    private sealed record UnaryNode(char Operator, Node Operand) : Node;

    private sealed record BinaryNode(string Operator, Node Left, Node Right) : Node;

    // A precedence-climbing parser. Each method returns null once Error is set.
    private sealed class Parser(string text)
    {
        private int _position;
        private int _nodeCount;

        public string? Error { get; private set; }

        public Node? ParseAll()
        {
            Node? node = ParseFull();
            if (node == null) return null;
            return Peek() == '\0' ? node : Fail($"Expected an operator before \"{text[_position..]}\".");
        }

        // "<" and ">" apply to everything after them, so they can only start an expression.
        private Node? ParseFull()
        {
            if (Peek() is not ('<' or '>') || PeekOperator() is not { Length: 1 }) return ParseBinary(1);
            if (!CountNode()) return null;

            char op = text[_position++];
            return ParseFull() is { } operand ? new UnaryNode(op, operand) : null;
        }

        private Node? ParseBinary(int minimumPrecedence)
        {
            Node? left = ParseUnary();
            while (left != null && PeekOperator() is { } op)
            {
                int precedence = _binaryOperators.First(o => o.Text == op).Precedence;
                if (precedence < minimumPrecedence) break;
                if (!CountNode()) return null;

                _position += op.Length;
                // "**" groups from the right, and everything else from the left.
                Node? right = ParseBinary(precedence == _powerPrecedence ? precedence : precedence + 1);
                left = right != null ? new BinaryNode(op, left, right) : null;
            }
            return left;
        }

        private Node? ParseUnary()
        {
            if (!CountNode()) return null;

            char c = Peek();
            if (c is '+' or '-' && TryReadAnonymousReference(out string anonymous)) return new SymbolNode(anonymous);
            if (c is not ('+' or '-' or '~' or '!')) return ParsePrimary();

            _position++;
            return ParseBinary(_powerPrecedence) is { } operand ? new UnaryNode(c, operand) : null;
        }

        private Node? ParsePrimary()
        {
            char c = Peek();
            switch (c)
            {
                case '\0':
                    return Fail(text.Length == 0 ? "A value is required." : $"\"{text}\" ends where a value was expected.");

                case '(':
                    _position++;
                    Node? inner = ParseFull();
                    if (inner == null) return null;
                    if (Peek() != ')') return Fail($"\"{text}\" is missing a closing parenthesis.");
                    _position++;
                    return inner;

                case '*':
                    _position++;
                    return new SymbolNode("*");

                case '$':
                    _position++;
                    return ParseNumber(NumberStyles.HexNumber, 16);

                case '%':
                    _position++;
                    return ParseNumber(NumberStyles.BinaryNumber, 2);
            }

            if (char.IsAsciiDigit(c)) return ParseNumber(NumberStyles.None, 10);
            if (char.IsAsciiLetter(c) || c == '_') return new SymbolNode(ReadWord());
            return Fail($"Expected a value at \"{text[_position..]}\".");
        }

        private Node? ParseNumber(NumberStyles style, int radix)
        {
            string digits = ReadWord();
            return int.TryParse(digits, style, CultureInfo.InvariantCulture, out int value) && value >= 0
                ? new NumberNode(value)
                : Fail($"\"{digits}\" isn't a valid base-{radix} number.");
        }

        private string ReadWord()
        {
            int start = _position;
            while (_position < text.Length && (char.IsAsciiLetterOrDigit(text[_position]) || text[_position] == '_')) _position++;
            return text[start.._position];
        }

        // A run of "+" or "-" with nothing after it to act on names an anonymous label.
        private bool TryReadAnonymousReference(out string name)
        {
            int end = _position;
            while (end < text.Length && text[end] == text[_position]) end++;
            name = text[_position..end];

            int next = end;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (next < text.Length && text[next] != ')') return false;

            _position = end;
            return true;
        }

        private string? PeekOperator()
        {
            Peek();
            foreach (var (op, _) in _binaryOperators)
                if (string.CompareOrdinal(text, _position, op, 0, op.Length) == 0) return op;
            return null;
        }

        // The next character that isn't whitespace, or '\0' at the end of the text.
        private char Peek()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position])) _position++;
            return _position < text.Length ? text[_position] : '\0';
        }

        private bool CountNode()
        {
            if (++_nodeCount <= _maxNodes) return true;
            Fail("The expression is too long.");
            return false;
        }

        private Node? Fail(string message)
        {
            Error ??= message;
            return null;
        }
    }

    #endregion
}

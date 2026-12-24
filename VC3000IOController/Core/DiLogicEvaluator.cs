namespace VC3000IOController.Core;

/// <summary>
/// Evaluates boolean expressions over DI1..DI8, e.g.:
/// "DI1 == 1 && DI2 == 1", "DI1=1 AND DI2=1", "(DI1 || DI2) && !DI3", "DI4 == 0".
/// </summary>
public static class DiLogicEvaluator
{
    private enum TokenKind
    {
        Identifier,
        Number,
        And,
        Or,
        Not,
        Eq,
        Neq,
        LParen,
        RParen,
        End
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    public static bool Evaluate(string expression, bool[] digitalInputs)
    {
        if (digitalInputs == null || digitalInputs.Length != IoSnapshot.DiCount)
        {
            throw new ArgumentException($"Expected {IoSnapshot.DiCount} digital inputs.", nameof(digitalInputs));
        }

        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new FormatException("DI logic condition cannot be empty.");
        }

        var tokens = Tokenize(expression);
        int pos = 0;
        bool result = ParseOr(tokens, ref pos, digitalInputs);
        if (tokens[pos].Kind != TokenKind.End)
        {
            throw new FormatException($"Unexpected token '{tokens[pos].Text}' in DI logic expression.");
        }
        return result;
    }

    private static bool ParseOr(List<Token> tokens, ref int pos, bool[] di)
    {
        bool left = ParseAnd(tokens, ref pos, di);
        while (tokens[pos].Kind == TokenKind.Or)
        {
            pos++;
            bool right = ParseAnd(tokens, ref pos, di);
            left = left || right;
        }
        return left;
    }

    private static bool ParseAnd(List<Token> tokens, ref int pos, bool[] di)
    {
        bool left = ParseUnary(tokens, ref pos, di);
        while (tokens[pos].Kind == TokenKind.And)
        {
            pos++;
            bool right = ParseUnary(tokens, ref pos, di);
            left = left && right;
        }
        return left;
    }

    private static bool ParseUnary(List<Token> tokens, ref int pos, bool[] di)
    {
        if (tokens[pos].Kind == TokenKind.Not)
        {
            pos++;
            return !ParseUnary(tokens, ref pos, di);
        }
        return ParsePrimary(tokens, ref pos, di);
    }

    private static bool ParsePrimary(List<Token> tokens, ref int pos, bool[] di)
    {
        var tok = tokens[pos];
        if (tok.Kind == TokenKind.LParen)
        {
            pos++;
            bool inner = ParseOr(tokens, ref pos, di);
            if (tokens[pos].Kind != TokenKind.RParen)
            {
                throw new FormatException("Missing closing ')' in DI logic expression.");
            }
            pos++;
            return inner;
        }

        if (tok.Kind == TokenKind.Identifier)
        {
            pos++;
            bool pinVal = ResolvePin(tok.Text, di);

            if (tokens[pos].Kind is TokenKind.Eq or TokenKind.Neq)
            {
                bool isEq = tokens[pos].Kind == TokenKind.Eq;
                pos++;
                bool rhs = ParseBoolLiteral(tokens, ref pos);
                return isEq ? pinVal == rhs : pinVal != rhs;
            }

            return pinVal;
        }

        throw new FormatException($"Expected DI1..DI8 or '(' near '{tok.Text}'.");
    }

    private static bool ResolvePin(string ident, bool[] di)
    {
        string upper = ident.ToUpperInvariant();
        if (upper.StartsWith("DI") && int.TryParse(upper.AsSpan(2), out int ch) && ch >= 1 && ch <= IoSnapshot.DiCount)
        {
            return di[ch - 1];
        }
        throw new FormatException($"Unknown input '{ident}'. Use DI1..DI{IoSnapshot.DiCount}.");
    }

    private static bool ParseBoolLiteral(List<Token> tokens, ref int pos)
    {
        var tok = tokens[pos];
        if (tok.Kind == TokenKind.Number)
        {
            pos++;
            if (tok.Text == "1") return true;
            if (tok.Text == "0") return false;
            throw new FormatException($"Expected 0 or 1, got '{tok.Text}'.");
        }
        if (tok.Kind == TokenKind.Identifier)
        {
            pos++;
            string upper = tok.Text.ToUpperInvariant();
            if (upper is "1" or "TRUE" or "HIGH" or "ON") return true;
            if (upper is "0" or "FALSE" or "LOW" or "OFF") return false;
        }
        throw new FormatException($"Expected 0/1 or HIGH/LOW near '{tok.Text}'.");
    }

    private static List<Token> Tokenize(string input)
    {
        var tokens = new List<Token>();
        int i = 0;

        while (i < input.Length)
        {
            char c = input[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '(') { tokens.Add(new Token(TokenKind.LParen, "(")); i++; continue; }
            if (c == ')') { tokens.Add(new Token(TokenKind.RParen, ")")); i++; continue; }

            if (c == '&')
            {
                if (i + 1 < input.Length && input[i + 1] == '&') i += 2;
                else i++;
                tokens.Add(new Token(TokenKind.And, "&&"));
                continue;
            }

            if (c == '|')
            {
                if (i + 1 < input.Length && input[i + 1] == '|') i += 2;
                else i++;
                tokens.Add(new Token(TokenKind.Or, "||"));
                continue;
            }

            if (c == '!')
            {
                if (i + 1 < input.Length && input[i + 1] == '=')
                {
                    tokens.Add(new Token(TokenKind.Neq, "!="));
                    i += 2;
                }
                else
                {
                    tokens.Add(new Token(TokenKind.Not, "!"));
                    i++;
                }
                continue;
            }

            if (c == '=')
            {
                if (i + 1 < input.Length && input[i + 1] == '=') i += 2;
                else i++;
                tokens.Add(new Token(TokenKind.Eq, "=="));
                continue;
            }

            if (char.IsDigit(c))
            {
                int start = i;
                while (i < input.Length && char.IsDigit(input[i])) i++;
                tokens.Add(new Token(TokenKind.Number, input[start..i]));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < input.Length && (char.IsLetterOrDigit(input[i]) || input[i] == '_')) i++;
                string word = input[start..i];
                string upper = word.ToUpperInvariant();
                if (upper == "AND") tokens.Add(new Token(TokenKind.And, word));
                else if (upper == "OR") tokens.Add(new Token(TokenKind.Or, word));
                else if (upper == "NOT") tokens.Add(new Token(TokenKind.Not, word));
                else tokens.Add(new Token(TokenKind.Identifier, word));
                continue;
            }

            throw new FormatException($"Invalid character '{c}' in DI logic expression.");
        }

        tokens.Add(new Token(TokenKind.End, string.Empty));
        return tokens;
    }
}

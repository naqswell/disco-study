using System;
using System.Collections.Generic;
using System.Text;

namespace DiscoStudy.Core
{
    public enum TokenKind
    {
        Word,
        Whitespace,
        Punctuation,
    }

    /// <summary>A slice of the original dialogue line.</summary>
    public readonly struct Token
    {
        public Token(TokenKind kind, string text, int start, int length)
        {
            Kind = kind;
            Text = text;
            Start = start;
            Length = length;
        }

        public TokenKind Kind { get; }

        public string Text { get; }

        /// <summary>Index in the original string where this token starts.</summary>
        public int Start { get; }

        public int Length { get; }

        public bool IsWord => Kind == TokenKind.Word;
    }

    /// <summary>
    /// Splits a dialogue line into word, whitespace and punctuation tokens.
    /// Tapping a word in the study panel is driven by these tokens, and the
    /// spans let the plugin keep the original line intact.
    /// </summary>
    public static class DialogueTokenizer
    {
        private static bool IsApostrophe(char c) => c == '\'' || c == '\u2019';

        private static bool IsJoiner(char c) => IsApostrophe(c) || c == '-' || c == '\u2010' || c == '\u2011';

        public static IReadOnlyList<Token> Tokenize(string? text)
        {
            var tokens = new List<Token>();
            if (string.IsNullOrEmpty(text))
            {
                return tokens;
            }

            var i = 0;
            var length = text!.Length;
            while (i < length)
            {
                var start = i;
                var c = text[i];

                if (char.IsWhiteSpace(c))
                {
                    while (i < length && char.IsWhiteSpace(text[i]))
                    {
                        i++;
                    }

                    Add(tokens, TokenKind.Whitespace, text, start, i - start);
                }
                else if (char.IsLetterOrDigit(c))
                {
                    i++;
                    while (i < length)
                    {
                        var next = text[i];
                        if (char.IsLetterOrDigit(next))
                        {
                            i++;
                        }
                        else if (IsJoiner(next) && i + 1 < length && char.IsLetterOrDigit(text[i + 1]))
                        {
                            // Apostrophes and hyphens inside a word: Don't, it’s, well-known.
                            i++;
                        }
                        else
                        {
                            break;
                        }
                    }

                    Add(tokens, TokenKind.Word, text, start, i - start);
                }
                else
                {
                    // Maximal run of punctuation/symbols, e.g. "...", "?!", quotes.
                    while (i < length && !char.IsWhiteSpace(text[i]) && !char.IsLetterOrDigit(text[i]))
                    {
                        i++;
                    }

                    Add(tokens, TokenKind.Punctuation, text, start, i - start);
                }
            }

            return tokens;
        }

        /// <summary>Word tokens only, in order.</summary>
        public static IEnumerable<string> Words(string? text)
        {
            foreach (var token in Tokenize(text))
            {
                if (token.IsWord)
                {
                    yield return token.Text;
                }
            }
        }

        /// <summary>Rebuilds the original string from the tokens.</summary>
        public static string Join(IEnumerable<Token> tokens)
        {
            var builder = new StringBuilder();
            foreach (var token in tokens)
            {
                builder.Append(token.Text);
            }

            return builder.ToString();
        }

        private static void Add(List<Token> tokens, TokenKind kind, string text, int start, int length)
        {
            tokens.Add(new Token(kind, text.Substring(start, length), start, length));
        }
    }
}

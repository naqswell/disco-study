using System.Linq;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class DialogueTokenizerTests
    {
        [Fact]
        public void Null_or_empty_gives_no_tokens()
        {
            Assert.Empty(DialogueTokenizer.Tokenize(null));
            Assert.Empty(DialogueTokenizer.Tokenize(string.Empty));
        }

        [Fact]
        public void Splits_words_whitespace_and_punctuation()
        {
            var tokens = DialogueTokenizer.Tokenize("Hello, world!");

            Assert.Equal(
                new[]
                {
                    (TokenKind.Word, "Hello"),
                    (TokenKind.Punctuation, ","),
                    (TokenKind.Whitespace, " "),
                    (TokenKind.Word, "world"),
                    (TokenKind.Punctuation, "!"),
                },
                tokens.Select(t => (t.Kind, t.Text)).ToArray());
        }

        [Fact]
        public void Spans_point_into_the_original_line()
        {
            const string line = "  \"Detective,\" she said.";
            var tokens = DialogueTokenizer.Tokenize(line);

            Assert.All(tokens, t => Assert.Equal(t.Text, line.Substring(t.Start, t.Length)));
            Assert.Equal(line, DialogueTokenizer.Join(tokens));
        }

        [Fact]
        public void Keeps_contractions_and_hyphenated_words_whole()
        {
            var words = DialogueTokenizer.Words("Don't do it—it\u2019s a well-known fact.").ToArray();

            Assert.Equal(new[] { "Don't", "do", "it", "it\u2019s", "a", "well-known", "fact" }, words);
        }

        [Fact]
        public void Keeps_numbers_inside_words_and_as_words()
        {
            var words = DialogueTokenizer.Words("Room 204, check-in at 3pm.").ToArray();

            Assert.Equal(new[] { "Room", "204", "check-in", "at", "3pm" }, words);
        }

        [Fact]
        public void Trailing_apostrophe_is_punctuation_not_part_of_word()
        {
            var tokens = DialogueTokenizer.Tokenize("pals' files");

            Assert.Equal(
                new[]
                {
                    (TokenKind.Word, "pals"),
                    (TokenKind.Punctuation, "'"),
                    (TokenKind.Whitespace, " "),
                    (TokenKind.Word, "files"),
                },
                tokens.Select(t => (t.Kind, t.Text)).ToArray());
        }

        [Fact]
        public void Handles_accented_letters_and_newlines()
        {
            var tokens = DialogueTokenizer.Tokenize("caf\u00e9 na\u00efve\n\nnext");

            Assert.Equal(new[] { "caf\u00e9", "na\u00efve", "next" }, DialogueTokenizer.Words("caf\u00e9 na\u00efve\n\nnext").ToArray());
            Assert.Equal("caf\u00e9 na\u00efve\n\nnext", DialogueTokenizer.Join(tokens));
        }

        [Fact]
        public void Rejoining_tokens_is_lossless()
        {
            var samples = new[]
            {
                "The road to Martinaise is long... and the wind is *cold*.",
                "  leading and trailing   spaces  ",
                "A dialogue line with \u201cquotes\u201d, (parentheses) and [brackets].",
                "multiple\n\nlines\tand\ttabs",
            };

            foreach (var sample in samples)
            {
                Assert.Equal(sample, DialogueTokenizer.Join(DialogueTokenizer.Tokenize(sample)));
            }
        }
    }
}

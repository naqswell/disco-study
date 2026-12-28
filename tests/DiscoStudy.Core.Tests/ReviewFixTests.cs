using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class WordFormsTests
    {
        [Theory]
        [InlineData("notes", "note")]
        [InlineData("uses", "use")]
        [InlineData("cares", "care")]
        [InlineData("sites", "site")]
        [InlineData("boxes", "box")]
        [InlineData("watches", "watch")]
        public void Plain_s_comes_before_es_so_silent_e_nouns_resolve_to_themselves(string word, string expected)
        {
            Assert.Contains(expected, WordForms.Candidates(word));
        }

        [Fact]
        public void Silent_e_plural_is_tried_before_the_es_strip()
        {
            var notes = WordForms.Candidates("notes");
            Assert.Equal("note", notes[1]);
            Assert.True(notes.ToList().IndexOf("note") < notes.ToList().IndexOf("not"));

            var uses = WordForms.Candidates("uses");
            Assert.True(uses.ToList().IndexOf("use") < uses.ToList().IndexOf("us"));

            var cares = WordForms.Candidates("cares");
            Assert.True(cares.ToList().IndexOf("care") < cares.ToList().IndexOf("car"));
        }

        [Fact]
        public void Consonant_y_comparatives_resolve_to_the_y_adjective()
        {
            Assert.Contains("happy", WordForms.Candidates("happier"));
            Assert.Contains("happy", WordForms.Candidates("happiest"));
            Assert.Contains("easy", WordForms.Candidates("easier"));
            Assert.Contains("easy", WordForms.Candidates("easiest"));
            Assert.Contains("happier", WordForms.Candidates("happier"));
        }
    }

    public class SentenceSplitterAbbreviationTests
    {
        [Fact]
        public void Abbreviations_and_decimals_do_not_split()
        {
            var sentences = SentenceSplitter.Split("\"Mr. Smith went home. It cost 3.5 reál. Dr. Kim agreed.\"");

            Assert.Equal(3, sentences.Count);
            Assert.StartsWith("\"Mr. Smith went home.", sentences[0]);
            Assert.StartsWith("It cost 3.5 reál.", sentences[1]);
            Assert.Equal("Dr. Kim agreed.\"", sentences[2]);
        }

        [Fact]
        public void Initials_and_month_abbreviations_do_not_split()
        {
            Assert.Equal(2, SentenceSplitter.Split("Meet at 5 p.m. sharp. Don't be late.").Count);
            Assert.Equal(2, SentenceSplitter.Split("J. R. R. Tolkien wrote it. It is long.").Count);
            Assert.Equal(2, SentenceSplitter.Split("It opened on Jan. 5. We were there.").Count);
        }

        [Fact]
        public void Abbreviation_at_the_end_of_a_text_is_fine()
        {
            Assert.Equal(new[] { "Ask Dr." }, SentenceSplitter.Split("Ask Dr.").ToArray());
        }
    }

    public class PromptAndCacheKeyTests
    {
        [Fact]
        public void Word_system_prompt_uses_the_learner_level()
        {
            var prompt = StudyPrompts.System("Russian", "A2");

            Assert.Contains("A2", prompt);
            Assert.DoesNotContain("simple B1", prompt);
            Assert.Contains("Russian", prompt);
        }

        [Fact]
        public void Cache_keys_change_with_the_learner_level_and_prompt_version()
        {
            var b1 = ExplanationCache.BuildKey("Russian", "m", "29:121", "Yes", "B1", "2");
            var a2 = ExplanationCache.BuildKey("Russian", "m", "29:121", "Yes", "A2", "2");
            var v1 = ExplanationCache.BuildKey("Russian", "m", "29:121", "Yes", "B1", "1");

            Assert.NotEqual(b1, a2);
            Assert.NotEqual(b1, v1);
            Assert.Equal(b1, ExplanationCache.BuildKey("Russian", "m", "29:121", "yes", "B1", "2"));

            var sentenceB1 = SentenceCache.BuildKey("Russian", "m", "29:121", 0, "Yes?", "B1", "2");
            var sentenceA2 = SentenceCache.BuildKey("Russian", "m", "29:121", 0, "Yes?", "A2", "2");
            Assert.NotEqual(sentenceB1, sentenceA2);
        }

        [Fact]
        public void Non_object_cache_file_is_ignored_instead_of_throwing()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-badcache-" + Guid.NewGuid().ToString("N"));
            var key = ExplanationCache.BuildKey("Russian", "m", "k", "w");
            File.WriteAllText(Path.Combine(dir + "-e.json.tmp"), string.Empty);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, key + ".json"), "[1,2,3]");
            var explanationCache = new ExplanationCache(dir);
            Assert.False(explanationCache.TryGet(key, out _));

            var sdir = dir + "-s";
            Directory.CreateDirectory(sdir);
            File.WriteAllText(Path.Combine(sdir, key + ".json"), "\"just a string\"");
            var sentenceCache = new SentenceCache(sdir);
            Assert.False(sentenceCache.TryGet(key, out _));
        }

        [Fact]
        public async Task Concurrent_cache_writes_leave_a_readable_entry()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-race-" + Guid.NewGuid().ToString("N"));
            var cache = new ExplanationCache(dir);
            var key = ExplanationCache.BuildKey("Russian", "m", "k", "w", "B1", "2");

            await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() =>
                cache.Set(key, new LlmExplanation("meaning " + i, "rephrase", "translation")))));

            Assert.True(cache.TryGet(key, out var stored));
            Assert.StartsWith("meaning ", stored.MeaningHere);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }

        [Fact]
        public void Tone_only_sentence_answer_is_not_empty()
        {
            var explanation = new SentenceExplanation(string.Empty, Array.Empty<SentenceChunk>(), "sarcastic", string.Empty, string.Empty, string.Empty);

            Assert.False(explanation.IsEmpty);
        }
    }

    public class ReducerReviewFixTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);

        private static TranscriptEntry Entry(int seq, string text)
        {
            return new TranscriptEntry(seq, TranscriptEntryKind.Line, new DialogueLine("Kim Kitsuragi", text, 29, 100 + seq), 0, DateTime.Now);
        }

        [Fact]
        public void Capture_update_keeps_the_same_options_instance_when_replies_did_not_change()
        {
            var options = new[] { new DialogueLine("You", "Ask about the case.", 0, 582) };
            var state = new StudyState(true, Line, options, null, 1);

            var next = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 393);
            var updated = StudyReducer.Reduce(state, new StudyAction.CaptureChanged(next, options.ToArray(), state.Transcript));

            Assert.NotSame(state, updated);
            Assert.Same(options, updated.Options);
            Assert.Equal(next, updated.Line);
        }

        [Fact]
        public void Capture_update_replaces_options_when_the_replies_changed()
        {
            var options = new[] { new DialogueLine("You", "Ask about the case.", 0, 582) };
            var state = new StudyState(true, Line, options, null, 1);
            var changed = new[] { new DialogueLine("You", "Leave.", 0, 583) };

            var updated = StudyReducer.Reduce(state, new StudyAction.CaptureChanged(Line, changed, state.Transcript));

            Assert.Same(changed, updated.Options);
        }

        [Fact]
        public void Follow_latest_releases_a_card_hold()
        {
            var transcript = new[] { Entry(1, "\"Yes?\"") };
            var card = new StudyCard(Line, "Yes", "yes", "yes", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.NotInitialised());
            var state = new StudyState(true, Line, Array.Empty<DialogueLine>(), card, 2, transcript, follow: false, cardHeld: true, unseen: 0);

            var followed = StudyReducer.Reduce(state, StudyAction.FollowLatest.Instance);

            Assert.True(followed.Follow);
            Assert.False(followed.CardHeld);
            Assert.Equal(0, followed.Unseen);
            Assert.Same(card, followed.Card);
        }

        [Fact]
        public void Count_appended_counts_everything_after_an_in_conversation_reset()
        {
            var previous = new[] { Entry(1, "\"One\""), Entry(2, "\"Two\""), Entry(3, "\"Three\""), Entry(4, "\"Four\"") };
            // Same conversation id but Seq restarted at 1 after a transcript reset.
            var next = new[] { Entry(1, "\"New one\""), Entry(2, "\"New two\"") };

            Assert.Equal(2, StudyReducer.CountAppended(previous, next));
        }

        [Fact]
        public void Count_appended_still_counts_only_new_entries_in_the_normal_case()
        {
            var previous = new[] { Entry(1, "\"One\""), Entry(2, "\"Two\"") };
            var next = new[] { Entry(1, "\"One\""), Entry(2, "\"Two\""), Entry(3, "\"Three\""), Entry(4, "\"Four\"") };

            Assert.Equal(2, StudyReducer.CountAppended(previous, next));
            Assert.Equal(0, StudyReducer.CountAppended(previous, previous));
        }
    }
}

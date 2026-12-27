using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class DialogueTranscriptTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 27, 19, 41, 0);

        private static TranscriptEntry[] Append(DialogueTranscript transcript, string speaker, string text, int conversation, int entry)
        {
            transcript.Append(speaker, text, conversation, entry, T0, out _);
            return transcript.ToArray();
        }

        [Fact]
        public void Blank_text_is_ignored()
        {
            var transcript = new DialogueTranscript();

            Assert.Equal(TranscriptAppendResult.Ignored, transcript.Append("", "", 29, 0, T0, out _));
            Assert.Equal(TranscriptAppendResult.Ignored, transcript.Append("Kim", "   ", 29, 1, T0, out _));
            Assert.Empty(transcript.Entries);
        }

        [Fact]
        public void Both_hooks_for_the_same_line_produce_one_entry()
        {
            var transcript = new DialogueTranscript();
            Append(transcript, "Kim Kitsuragi", "\"Yes?\"", 29, 121);

            Assert.Equal(TranscriptAppendResult.Duplicate, transcript.Append("Kim Kitsuragi", "\"Yes?\"", 29, 121, T0, out _));
            Assert.Single(transcript.Entries);
            Assert.Equal(1, transcript.Entries[0].Seq);
        }

        [Fact]
        public void Same_key_with_different_text_updates_the_last_entry_in_place()
        {
            var transcript = new DialogueTranscript();
            Append(transcript, "Kim Kitsuragi", "\"Yes", 29, 121);

            Assert.Equal(TranscriptAppendResult.Updated, transcript.Append("Kim Kitsuragi", "\"Yes?\"", 29, 121, T0, out var entry));
            Assert.Single(transcript.Entries);
            Assert.Equal("\"Yes?\"", transcript.Entries[0].Line.Text);
            Assert.Equal(1, transcript.Entries[0].Seq);
            Assert.Same(transcript.Entries[0], entry);
        }

        [Fact]
        public void Same_key_two_entries_back_is_a_duplicate_but_older_is_a_new_occurrence()
        {
            var transcript = new DialogueTranscript();
            Append(transcript, "Kim Kitsuragi", "\"Yes?\"", 29, 121);
            Append(transcript, "You", "\"Tell me about the case again.\"", 29, 582);

            Assert.Equal(TranscriptAppendResult.Duplicate, transcript.Append("Kim Kitsuragi", "\"Yes?\"", 29, 121, T0, out _));
            Assert.Equal(2, transcript.Entries.Count);

            Append(transcript, "Kim Kitsuragi", "\"What do you want to know?\"", 29, 393);
            Append(transcript, "You", "\"Hm.\"", 29, 600);

            // 29:121 is now older than the last two entries: a loop back is a real new entry.
            Assert.Equal(TranscriptAppendResult.Appended, transcript.Append("Kim Kitsuragi", "\"Yes?\"", 29, 121, T0, out var again));
            Assert.Equal(5, transcript.Entries.Count);
            Assert.Equal(5, again!.Seq);
        }

        [Fact]
        public void Player_lines_are_You_entries_and_close_the_beat()
        {
            var transcript = new DialogueTranscript();
            Append(transcript, "Kim Kitsuragi", "\"Yes?\"", 29, 121);
            Append(transcript, "You", "\"Tell me about the case again.\"", 29, 582);
            Append(transcript, "Kim Kitsuragi", "\"What do you want to know?\"", 29, 393);
            Append(transcript, "Logic", "Something is off here.", 29, 400);

            var entries = transcript.Entries;
            Assert.Equal(TranscriptEntryKind.You, entries[1].Kind);
            Assert.Equal(TranscriptEntryKind.Line, entries[2].Kind);
            Assert.Equal(entries[0].BeatId, entries[1].BeatId);
            Assert.NotEqual(entries[1].BeatId, entries[2].BeatId);
            Assert.Equal(entries[2].BeatId, entries[3].BeatId);
        }

        [Fact]
        public void A_new_conversation_resets_the_transcript()
        {
            var transcript = new DialogueTranscript();
            Append(transcript, "Kim Kitsuragi", "\"Yes?\"", 29, 121);
            Append(transcript, "You", "\"Tell me more.\"", 29, 582);

            Append(transcript, "Cuno", "Fuck off.", 30, 12);

            Assert.Single(transcript.Entries);
            Assert.Equal(30, transcript.ConversationId);
            Assert.Equal("Cuno", transcript.Entries[0].Line.Speaker);
            Assert.Equal(1, transcript.Entries[0].Seq);
        }

        [Fact]
        public void Capacity_drops_the_oldest_entries()
        {
            var transcript = new DialogueTranscript(capacity: 3);
            for (var i = 1; i <= 5; i++)
            {
                Append(transcript, "Kim", "Line " + i, 29, i);
            }

            Assert.Equal(3, transcript.Entries.Count);
            Assert.Equal("Line 3", transcript.Entries[0].Line.Text);
            Assert.Equal("Line 5", transcript.Entries[2].Line.Text);
            Assert.Equal(5, transcript.Entries[2].Seq);
        }
    }

    public class TranscriptReducerTests
    {
        private const string SampleTsv = "case\tn\ta legal proceeding\tlawsuit, suit\n";
        private static readonly DialogueLine LineA = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);
        private static readonly DialogueLine LineB = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 393);
        private static readonly DialogueLine LineC = new DialogueLine("You", "\"Tell me about the case again.\"", 29, 582);
        private static readonly DialogueLine Reply = new DialogueLine("You", "\"Tell me about the case again.\"", 29, 582);

        private static StudyStore Store()
        {
            var cache = new ExplanationCache(Path.Combine(Path.GetTempPath(), "discostudy-transcript-" + Guid.NewGuid().ToString("N")));
            return new StudyStore(new StudyDependencies(
                new LlmSettings { TargetLanguage = "Russian", Model = "m" },
                WordNetDictionary.Load(new StringReader(SampleTsv)),
                cache));
        }

        private static TranscriptEntry[] Entries(params string[] speakersAndTexts)
        {
            var transcript = new DialogueTranscript();
            var entries = new TranscriptEntry[speakersAndTexts.Length / 2];
            var conversations = new[] { 29, 121, 29, 393, 29, 582, 29, 600 };
            for (var i = 0; i < entries.Length; i++)
            {
                var speaker = speakersAndTexts[i * 2];
                var text = speakersAndTexts[(i * 2) + 1];
                var conversation = i < 4 ? conversations[i * 2] : 29;
                var entry = i < 4 ? conversations[(i * 2) + 1] : 600 + i;
                transcript.Append(speaker, text, conversation, entry, DateTime.Now, out var appended);
                entries[i] = appended!;
            }

            return entries;
        }

        [Fact]
        public void Following_appends_without_unseen_count()
        {
            var store = Store();
            var first = Entries("Kim Kitsuragi", "\"Yes?\"");
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>(), first));

            var second = Entries("Kim Kitsuragi", "\"Yes?\"", "Kim Kitsuragi", "\"What do you want to know?\"");
            store.Dispatch(new StudyIntent.CaptureChanged(LineB, Array.Empty<DialogueLine>(), second));

            Assert.True(store.State.Follow);
            Assert.Equal(0, store.State.Unseen);
            Assert.Equal(2, store.State.Transcript.Count);
            Assert.Equal("29:393", store.State.Line!.Key);
        }

        [Fact]
        public void Browsing_pauses_follow_and_counts_new_lines_until_follow_latest()
        {
            var store = Store();
            var one = Entries("Kim Kitsuragi", "\"Yes?\"");
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>(), one));

            store.Dispatch(new StudyIntent.BrowseStarted(BrowseReason.ScrollUp));
            Assert.False(store.State.Follow);

            var two = Entries("Kim Kitsuragi", "\"Yes?\"", "Kim Kitsuragi", "\"What do you want to know?\"");
            store.Dispatch(new StudyIntent.CaptureChanged(LineB, Array.Empty<DialogueLine>(), two));
            Assert.False(store.State.Follow);
            Assert.Equal(1, store.State.Unseen);
            Assert.Equal(2, store.State.Transcript.Count);

            store.Dispatch(StudyIntent.FollowLatest.Instance);
            Assert.True(store.State.Follow);
            Assert.Equal(0, store.State.Unseen);
        }

        [Fact]
        public void Tapping_a_word_holds_the_view_and_dismissing_resumes_following()
        {
            var store = Store();
            var one = Entries("Kim Kitsuragi", "\"Yes?\"");
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>(), one));
            store.Dispatch(new StudyIntent.WordTapped(LineA, "case", anchorSeq: 1));

            Assert.NotNull(store.State.Card);
            Assert.True(store.State.CardHeld);
            Assert.False(store.State.Follow);
            Assert.Equal(1, store.State.CardAnchorSeq);

            store.Dispatch(StudyIntent.DismissCard.Instance);

            Assert.Null(store.State.Card);
            Assert.True(store.State.Follow);
            Assert.False(store.State.CardHeld);
            Assert.Equal(0, store.State.Unseen);
        }

        [Fact]
        public void Scrolling_by_hand_releases_the_card_hold_so_dismiss_does_not_jump_to_latest()
        {
            var store = Store();
            var one = Entries("Kim Kitsuragi", "\"Yes?\"");
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>(), one));
            store.Dispatch(new StudyIntent.WordTapped(LineA, "case"));
            store.Dispatch(new StudyIntent.BrowseStarted(BrowseReason.ScrollUp));

            Assert.True(store.State.CardHeld == false);
            Assert.False(store.State.Follow);

            store.Dispatch(StudyIntent.DismissCard.Instance);

            Assert.Null(store.State.Card);
            Assert.False(store.State.Follow);
        }

        [Fact]
        public void Closing_keeps_the_transcript_and_reopening_restores_it_at_the_bottom()
        {
            var store = Store();
            var entries = Entries("Kim Kitsuragi", "\"Yes?\"", "Kim Kitsuragi", "\"What do you want to know?\"");
            store.Dispatch(new StudyIntent.Open(LineB, new[] { Reply }, entries));
            store.Dispatch(StudyIntent.Close.Instance);

            Assert.False(store.State.IsOpen);
            Assert.Equal(2, store.State.Transcript.Count);

            store.Dispatch(new StudyIntent.Open(LineB, new[] { Reply }, entries));
            Assert.True(store.State.IsOpen);
            Assert.True(store.State.Follow);
            Assert.Equal(0, store.State.Unseen);
            Assert.Equal(2, store.State.Transcript.Count);
        }

        [Fact]
        public void Conversation_change_counts_all_new_entries_as_unseen_while_browsing()
        {
            var store = Store();
            var entries = Entries("Kim Kitsuragi", "\"Yes?\"");
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>(), entries));
            store.Dispatch(new StudyIntent.BrowseStarted(BrowseReason.ScrollUp));

            var nextConversation = new DialogueTranscript();
            nextConversation.Append("Cuno", "Fuck off.", 30, 12, DateTime.Now, out _);
            nextConversation.Append("You", "Hello.", 30, 13, DateTime.Now, out _);
            var next = nextConversation.ToArray();
            var nextLine = new DialogueLine("You", "Hello.", 30, 13);

            store.Dispatch(new StudyIntent.CaptureChanged(nextLine, Array.Empty<DialogueLine>(), next));

            Assert.Equal(2, store.State.Unseen);
            Assert.Equal(2, store.State.Transcript.Count);
            Assert.Equal(30, store.State.Transcript[0].ConversationId);
        }
    }
}

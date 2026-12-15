using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>The Intervals and chords ear drill (docs/ux.md "Intervals and chords").</summary>
public sealed class IntervalDrillTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 18, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("pianocoach-intervals-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static EarKind K(string key) => EarKind.OfKey(key)!;

    private static IntervalPrompt Hear(IntervalDrill d, long atMs = 0)
    {
        var p = d.Next()!;
        d.Listened(atMs);
        return p;
    }

    private static IntervalAnswer PlayAll(IntervalDrill d, IntervalPrompt p, long atMs = 1000)
    {
        IntervalAnswer a = new IntervalAnswer.Ignored();
        foreach (var pitch in p.Pitches)
        {
            a = d.Played(pitch, atMs);
        }

        foreach (var pitch in p.Pitches)
        {
            d.Released(pitch);
        }

        return a;
    }

    private static int WrongKey(IntervalPrompt p) => Enumerable.Range(30, 80).First(k => !p.Pitches.Contains(k));

    /// <summary>A drill whose next prompt is played together (level 4 picks one within a few tries for this seed).</summary>
    private static (IntervalDrill Drill, IntervalPrompt Prompt) Together(int seed = 1)
    {
        for (var s = seed; ; s++)
        {
            var d = new IntervalDrill(4, new Random(s));
            var p = d.Next()!;
            if (p.Together)
            {
                d.Listened(0);
                return (d, p);
            }
        }
    }

    [Fact]
    public void EachLevelAddsItsKindsToTheLevelsBefore()
    {
        string Keys(IEnumerable<EarKind> ks) => string.Join(" ", ks.Select(k => k.Key));
        Assert.Equal("M2:up M3:up P5:up P8:up", Keys(IntervalLevels.NewAt(1)));
        Assert.Equal("m3:up P4:up M6:up M2:down M3:down P5:down P8:down m3:down P4:down M6:down", Keys(IntervalLevels.NewAt(2)));
        Assert.Equal("m2:up m2:down TT:up TT:down m6:up m6:down m7:up m7:down M7:up M7:down", Keys(IntervalLevels.NewAt(3)));
        Assert.Equal(12, IntervalLevels.NewAt(4).Count);
        Assert.All(IntervalLevels.NewAt(4), k => Assert.Equal(EarDirection.Together, k.Direction));
        Assert.Equal("maj:up maj:down maj:together min:up min:down min:together", Keys(IntervalLevels.NewAt(5)));
        Assert.Equal(4 + 10 + 10 + 12 + 6, IntervalLevels.UpTo(5).Count);
        Assert.Equal(IntervalLevels.UpTo(5).Count, IntervalLevels.UpTo(5).Distinct().Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void PromptsComeFromTheLevelAboutHalfFromItsNewKindsWithTheLowestNoteInRange(int level)
    {
        var random = new Random(level);
        var prompts = Enumerable.Range(0, 4000).Select(_ => IntervalLevels.Prompt(level, random)).ToList();
        var all = IntervalLevels.UpTo(level).ToHashSet();
        var fresh = IntervalLevels.NewAt(level).ToHashSet();
        Assert.All(prompts, p => Assert.Contains(p.Kind, all));
        Assert.Equal(all.Count, prompts.Select(p => p.Kind).Distinct().Count());
        var share = prompts.Count(p => fresh.Contains(p.Kind)) / (double)prompts.Count;
        var expected = 0.5 + (0.5 * fresh.Count / all.Count);
        Assert.InRange(share, expected - 0.04, expected + 0.04);
        Assert.All(prompts, p => Assert.InRange(p.Low, 48, p.Kind.Item.IsTriad ? 67 : 72));
        var lows = prompts.Where(p => !p.Kind.Item.IsTriad).Select(p => p.Low).ToHashSet();
        Assert.Contains(48, lows);
        Assert.Contains(72, lows);
        Assert.Contains(lows, DrillNote.IsBlack);
        if (level == 5)
        {
            var triadLows = prompts.Where(p => p.Kind.Item.IsTriad).Select(p => p.Low).ToHashSet();
            Assert.Equal(67, triadLows.Max());
        }
    }

    [Theory]
    [InlineData("m6:down", 61, "C#4 A4", "Starts on A4", new[] { 69, 61 })]
    [InlineData("M3:up", 63, "Eb4 G4", "Starts on E♭4", new[] { 63, 67 })]
    [InlineData("TT:together", 60, "C4 F#4", "Lowest note C4", new[] { 60, 66 })]
    [InlineData("maj:up", 61, "Db4 F4 Ab4", "Starts on D♭4", new[] { 61, 65, 68 })]
    [InlineData("min:down", 54, "F#3 A3 C#4", "Starts on C♯4", new[] { 61, 57, 54 })]
    [InlineData("P8:up", 72, "C5 C6", "Starts on C5", new[] { 72, 84 })]
    public void APromptIsSpeltFromItsLowestNoteAndSoundsInItsDirection(string kind, int low, string notes, string given, int[] pitches)
    {
        var p = new IntervalPrompt(K(kind), low);
        Assert.Equal(notes, string.Join(" ", p.Notes.Select(n => n.Name)));
        Assert.Equal(given, p.GivenLine);
        Assert.Equal(pitches, p.Pitches);
        Assert.Equal(p.Kind.Item.Semitones.Select(s => low + s), p.Notes.Select(n => n.Midi));
    }

    [Fact]
    public void APromptIsNeverTheOneBeforeAndAMissedPromptComesBackOnceWithinTheNextThree()
    {
        for (var seed = 0; seed < 50; seed++)
        {
            var d = new IntervalDrill(1, new Random(seed), prompts: 40);
            string? before = null;
            var missedAt = new Dictionary<string, int>();
            for (var i = 1; !d.IsOver; i++)
            {
                var p = Hear(d);
                Assert.NotEqual(before, p.Id);
                before = p.Id;
                if (missedAt.Remove(p.Id, out var at))
                {
                    Assert.InRange(i - at, 2, 3);
                }

                Assert.DoesNotContain(missedAt, m => i - m.Value > 3);
                if (i % 5 == 0)
                {
                    d.ShowNotes();
                    missedAt[p.Id] = i;
                }

                PlayAll(d, p);
            }
        }
    }

    [Fact]
    public void KeysWhileTheSoundPlaysAreIgnoredAndAWrongKeyUpOrDownIsAMissThatRestartsTheAnswer()
    {
        var d = new IntervalDrill(2, new Random(3));
        var p = d.Next()!;
        Assert.False(p.Together);
        Assert.IsType<IntervalAnswer.Ignored>(d.Played(p.Pitches[0], 0));
        d.Released(p.Pitches[0]);
        d.Listened(500);

        Assert.Equal(new IntervalAnswer.Progress(1), d.Played(p.Pitches[0], 600));
        Assert.Equal(new IntervalAnswer.Wrong(p.Pitches[0]), d.Played(p.Pitches[0], 700));
        Assert.Equal(0, d.Count);
        Assert.Equal(new IntervalAnswer.Wrong(p.Pitches[1]), d.Played(p.Pitches[1], 800));

        var right = Assert.IsType<IntervalAnswer.Right>(PlayAll(d, p, 2500));
        Assert.False(right.FirstTry);
        Assert.Equal(2000, right.ResponseMs);
        Assert.Null(d.Prompt);
    }

    [Fact]
    public void TogetherIsRightWhenAllTheNotesAreDownInAnyOrder()
    {
        var (d, p) = Together();
        var order = p.Pitches.Reverse().ToList();
        Assert.Equal(new IntervalAnswer.Progress(1), d.Played(order[0], 100));
        d.Released(order[0]);
        Assert.Equal(0, d.Count);
        Assert.Equal(new IntervalAnswer.Progress(1), d.Played(order[0], 200));
        var right = Assert.IsType<IntervalAnswer.Right>(d.Played(order[1], 300));
        Assert.True(right.FirstTry);
        Assert.Equal(300, right.ResponseMs);
    }

    [Fact]
    public void AHeldWrongKeyNeverCountsAsRightUntilItIsLifted()
    {
        var (d, p) = Together();
        var wrong = WrongKey(p);
        Assert.Equal(new IntervalAnswer.Wrong(wrong), d.Played(wrong, 100));

        // Every note of the prompt down while the wrong key is still held: no answer.
        foreach (var pitch in p.Pitches)
        {
            Assert.IsType<IntervalAnswer.Progress>(d.Played(pitch, 200));
        }

        Assert.NotNull(d.Prompt);
        Assert.Equal(0, d.Answered);

        // Lifted: the player plays it again and it is right, but not at the first try.
        d.Released(wrong);
        foreach (var pitch in p.Pitches)
        {
            d.Released(pitch);
        }

        var right = Assert.IsType<IntervalAnswer.Right>(PlayAll(d, p, 900));
        Assert.False(right.FirstTry);
    }

    [Fact]
    public void AWrongKeyStillDownFromWhileTheSoundPlayedBlocksATogetherAnswerButIsNoMiss()
    {
        var (d, p) = Together();
        d.Replay();
        var wrong = WrongKey(p);
        Assert.IsType<IntervalAnswer.Ignored>(d.Played(wrong, 50));
        d.Listened(100);
        foreach (var pitch in p.Pitches)
        {
            Assert.IsType<IntervalAnswer.Progress>(d.Played(pitch, 200));
        }

        Assert.Equal(0, d.Answered);
        d.Released(wrong);
        foreach (var pitch in p.Pitches)
        {
            d.Released(pitch);
        }

        Assert.True(Assert.IsType<IntervalAnswer.Right>(PlayAll(d, p, 900)).FirstTry);
    }

    [Fact]
    public void AWrongKeyTogetherClearsTheNotesAlreadyDown()
    {
        var (d, p) = Together();
        d.Played(p.Pitches[0], 100);
        d.Played(WrongKey(p), 150);
        d.Released(WrongKey(p));
        Assert.Equal(0, d.Count);

        // The first note still down does not count again: the rest alone is not an answer.
        Assert.IsType<IntervalAnswer.Progress>(d.Played(p.Pitches[^1], 200));
        Assert.Equal(0, d.Answered);
    }

    [Fact]
    public void ReplayIsCountedAndRestartsTheAnswerButIsNotAMissAndAnInterruptedSoundsNextReplayIsFree()
    {
        var d = new IntervalDrill(1, new Random(4));
        var p = Hear(d);
        d.Played(p.Pitches[0], 100);
        d.Replay();
        Assert.Equal(1, d.Replays);
        Assert.False(d.Answering);
        Assert.Equal(0, d.Count);
        Assert.IsType<IntervalAnswer.Ignored>(d.Played(p.Pitches[0], 200));
        d.Listened(300);
        Assert.True(Assert.IsType<IntervalAnswer.Right>(PlayAll(d, p)).FirstTry);

        d.Next();
        d.Interrupted();
        d.Replay();
        Assert.Equal(1, d.Replays);
    }

    [Fact]
    public void ShowNotesIsOneMissPerPrompt()
    {
        var d = new IntervalDrill(1, new Random(5));
        var p = Hear(d);
        d.ShowNotes();
        Assert.True(d.NotesShown);
        d.Played(WrongKey(p), 100);
        var right = Assert.IsType<IntervalAnswer.Right>(PlayAll(d, p));
        Assert.False(right.FirstTry);
        Assert.Equal(1, d.Answered);
        Assert.Equal(0, d.RightFirstTry);
        Assert.Equal(1, Assert.Single(d.Record(T0).MostMissed()).Value);
    }

    [Fact]
    public void ThreeFirstTryInARowRaiseTheLevelUpToFiveAndTwoMissesAmongTheLastFourLowerItDownToOne()
    {
        var d = new IntervalDrill(4, new Random(6), prompts: 40);
        var changes = new List<int>();
        for (var i = 0; i < 6; i++)
        {
            changes.Add(((IntervalAnswer.Right)PlayAll(d, Hear(d))).LevelChange);
        }

        Assert.Equal([0, 0, 1, 0, 0, 0], changes);
        Assert.Equal(5, d.Level);

        changes.Clear();
        for (var i = 0; i < 4; i++)
        {
            var p = Hear(d);
            if (i is 0 or 2)
            {
                d.ShowNotes();
            }

            changes.Add(((IntervalAnswer.Right)PlayAll(d, p)).LevelChange);
        }

        Assert.Equal([0, 0, -1, 0], changes);
        Assert.Equal(4, d.Level);

        var low = new IntervalDrill(1, new Random(7));
        for (var i = 0; i < 2; i++)
        {
            var p = Hear(low);
            low.ShowNotes();
            Assert.Equal(0, ((IntervalAnswer.Right)PlayAll(low, p)).LevelChange);
        }

        Assert.Equal(1, low.Level);
    }

    [Fact]
    public void ASetIsTenPromptsAndItsRecordHasTheSummaryAndPerKindCounts()
    {
        var d = new IntervalDrill(3, new Random(8));
        var heard = new Dictionary<string, int>();
        var i = 0;
        while (d.Next() is { } p)
        {
            d.Listened(i * 10_000);
            heard[p.Kind.Key] = heard.GetValueOrDefault(p.Kind.Key) + 1;
            if (i is 1 or 4)
            {
                d.ShowNotes();
            }

            if (i == 2)
            {
                d.Replay();
                d.Listened(i * 10_000);
            }

            PlayAll(d, p, (i * 10_000) + 1000 + (i * 100));
            i++;
        }

        Assert.Equal(10, i);
        var r = d.Record(T0, "s1");
        Assert.Equal(10, r.Answered);
        Assert.Equal(8, r.RightFirstTry);
        Assert.Equal(1, r.Replays);
        Assert.Equal(1450, r.MedianMs);
        Assert.Equal(3, r.StartLevel);
        Assert.Equal(heard, r.Heard);
        Assert.Equal(8, r.Right.Values.Sum());
        Assert.True(IntervalHistory.IsValid(r));
        Assert.Equal(2, r.MostMissed().Sum(m => m.Value));
        Assert.Equal("8/10 · Level " + r.EndLevel, IntervalHistory.Brief(r));
    }

    [Fact]
    public void MostMissedNamesTheKindsAndAccuracyListsThoseHeardThreeTimesLowestFirst()
    {
        var a = Rec("a", 1, new() { ["m6:down"] = 3, ["P5:up"] = 2, ["M3:up"] = 1 }, new() { ["m6:down"] = 1, ["P5:up"] = 1 });
        Assert.Equal(new KeyValuePair<string, int>[] { new("Minor 6th, down", 2), new("Major 3rd, up", 1), new("Perfect 5th, up", 1) }, a.MostMissed());
        var b = Rec("b", 2, new() { ["P5:up"] = 1, ["M3:up"] = 1 }, new() { ["P5:up"] = 1, ["M3:up"] = 1 });

        var acc = IntervalAccuracy.Of([a, b]);
        Assert.Equal(["Minor 6th, down", "Perfect 5th, up"], acc.Select(x => x.Label));
        Assert.Equal([33, 67], acc.Select(x => x.Percent));
    }

    private static IntervalRecord Rec(string id, int minutes, Dictionary<string, int> heard, Dictionary<string, int> right, int endLevel = 2) =>
        new(id, T0.AddMinutes(minutes), heard.Values.Sum(), right.Values.Sum(), 0, 1400, 1, endLevel, heard, right);

    private static IntervalRecord Set(string id, int minutes, int endLevel = 2) =>
        Rec(id, minutes, new() { ["M2:up"] = 6, ["P5:up"] = 4 }, new() { ["M2:up"] = 5, ["P5:up"] = 3 }, endLevel);

    [Fact]
    public void ARecordWithCountsThatDoNotAddUpOrAnUnknownKindIsNotValid()
    {
        var s = Set("x", 1);
        Assert.True(IntervalHistory.IsValid(s));
        Assert.False(IntervalHistory.IsValid(s with { Answered = 11 }));
        Assert.False(IntervalHistory.IsValid(s with { Heard = new Dictionary<string, int> { ["M2:sideways"] = 6, ["P5:up"] = 4 } }));
        Assert.False(IntervalHistory.IsValid(s with { Right = new Dictionary<string, int> { ["M2:up"] = 7, ["P5:up"] = 1 } }));
        Assert.False(IntervalHistory.IsValid(s with { Right = new Dictionary<string, int> { ["M3:up"] = 8 } }));
    }

    [Fact]
    public async Task CountsThatAddUpPastTheLargestNumberAreNotValidAndTheFileIsSetAside()
    {
        var huge = Set("x", 1) with { Answered = int.MaxValue, RightFirstTry = 0, Heard = new Dictionary<string, int> { ["M2:up"] = int.MaxValue, ["P5:up"] = 1 }, Right = new Dictionary<string, int>() };
        Assert.False(IntervalHistory.IsValid(huge));

        var path = Path.Combine(_dir, "intervals-huge.json");
        using (var store = new IntervalStore(path))
        {
            await store.AddAsync(Set("first", 1));
        }

        var text = File.ReadAllText(path);
        File.WriteAllText(path, text.Replace("\"M2:up\":6", "\"M2:up\":2147483647", StringComparison.Ordinal).Replace("\"P5:up\":4", "\"P5:up\":3", StringComparison.Ordinal));
        Assert.NotEqual(text, File.ReadAllText(path));
        using var bad = new IntervalStore(path);
        var state = await bad.LoadAsync();
        Assert.Empty(state.Sets);
        Assert.Equal("intervals-huge.json.unreadable", state.SetAsideAs);
    }

    [Fact]
    public async Task SetsAreSavedNewestFirstAndANewSetStartsWhereTheNewestEndedAndABadFileIsSetAside()
    {
        var path = Path.Combine(_dir, "intervals-a.json");
        using (var store = new IntervalStore(path))
        {
            Assert.Equal(1, IntervalHistory.StartLevel((await store.LoadAsync()).Sets));
            await store.AddAsync(Set("first", 1, endLevel: 3));
            await store.AddAsync(Set("second", 2, endLevel: 4));
            Assert.Throws<ArgumentException>(() => { _ = store.AddAsync(Set("bad", 3) with { Replays = -1 }); });
        }

        using (var reopened = new IntervalStore(path))
        {
            var sets = (await reopened.LoadAsync()).Sets;
            Assert.Equal(["second", "first"], sets.Select(s => s.Id));
            Assert.Equal(4, IntervalHistory.StartLevel(sets));
            Assert.Equal(5, sets[0].Right["M2:up"]);
        }

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"endLevel\":4", "\"endLevel\":6", StringComparison.Ordinal));
        using var bad = new IntervalStore(path);
        var state = await bad.LoadAsync();
        Assert.Empty(state.Sets);
        Assert.Equal("intervals-a.json.unreadable", state.SetAsideAs);
    }

    [Fact]
    public async Task SetsAreKeptApartFromTheOtherDrillsAndDeletingAProfileDeletesOnlyItsSets()
    {
        using var profiles = new ProfileStore(_dir);
        await profiles.LoadAsync();
        var mia = (await profiles.CreateAsync("Mia", "🐱")).Profiles[^1];
        var leo = (await profiles.CreateAsync("Leo", "🐼")).Profiles[^1];
        Assert.Equal(4, new[] { profiles.IntervalsPath(mia), profiles.EarPath(mia), profiles.DrillPath(mia), profiles.KeysPath(mia) }.Distinct().Count());
        using var miaSets = new IntervalStore(profiles.IntervalsPath(mia));
        using var leoSets = new IntervalStore(profiles.IntervalsPath(leo));
        await miaSets.AddAsync(Set("m1", 1));
        await leoSets.AddAsync(Set("l1", 1));

        await profiles.DeleteAsync(mia.Id);

        Assert.False(File.Exists(profiles.IntervalsPath(mia)));
        await Assert.ThrowsAsync<IOException>(() => miaSets.AddAsync(Set("late", 2)));
        Assert.False(File.Exists(profiles.IntervalsPath(mia)));
        Assert.Equal(["l1"], (await leoSets.LoadAsync()).Sets.Select(s => s.Id));
    }

    [Theory]
    [InlineData("M3:up", 63, "G", false)]
    [InlineData("m6:down", 49, "F", false)]
    [InlineData("min:together", 61, "G", true)]
    public void RealVerovioEngravesThePromptOnOneStaffWithNoTimeSignature(string kind, int low, string sign, bool chord)
    {
        var p = new IntervalPrompt(K(kind), low);
        var xml = IntervalScore.MusicXml(p);
        Assert.Contains($"<sign>{sign}</sign>", xml, StringComparison.Ordinal);
        Assert.Equal(chord ? p.Notes.Count - 1 : 0, xml.Split("<chord/>").Length - 1);
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var page = Assert.Single(ScoreDocument.Render(tk, xml, 1000));
        Assert.Single(page.Systems!);
        Assert.Equal(Enumerable.Range(0, p.Notes.Count).Select(IntervalScore.NoteId).Order(), page.Heads!.Select(h => h.Id).Order());
        Assert.DoesNotContain("meterSig", page.Svg, StringComparison.Ordinal);
        if (!chord)
        {
            Assert.Equal(Enumerable.Range(0, p.Notes.Count).Select(IntervalScore.NoteId), page.Heads!.OrderBy(h => h.X).Select(h => h.Id));
        }
    }
}

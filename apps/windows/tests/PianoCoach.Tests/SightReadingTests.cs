using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>Sight-reading (docs/ux.md "Sight-reading"): the excerpts of each level, unseen excerpts, adapting and the saved records.</summary>
public sealed class SightReadingTests : IDisposable
{
    private const int Seeds = 400;
    private static readonly int[] FourFour = [4];
    private static readonly int[] Meters = [3, 4];
    private static readonly DateTimeOffset T0 = new(2027, 1, 10, 18, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("pianocoach-sight-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static IEnumerable<SightExcerpt> Excerpts(int level) =>
        Enumerable.Range(0, Seeds).Select(seed => SightReading.Excerpt(level, new Random(seed)));

    private static SightRecord Record(int minutes, int level, int stars, string identity = "x") =>
        new(T0.AddMinutes(minutes), level, identity, 20, 18, 2, 1, stars, 15);

    public static TheoryData<int> Levels => [1, 2, 3, 4, 5, 6];

    [Theory]
    [MemberData(nameof(Levels))]
    public void EachLevelKeepsToItsKeysMeterLengthAndHands(int level)
    {
        foreach (var e in Excerpts(level))
        {
            Assert.Contains(e.Key, SightReading.Keys(level));
            Assert.Contains(e.Beats, level < 3 ? FourFour : Meters);
            Assert.Equal(level == 6 ? 8 : 4, e.Measures);
            Assert.Equal(SightReading.Tempo(level), e.TempoBpm);
            switch (level)
            {
                case 1:
                    Assert.NotEmpty(e.Right);
                    Assert.Empty(e.Left);
                    break;
                case 2:
                    Assert.Empty(e.Right);
                    Assert.NotEmpty(e.Left);
                    break;
                case 3:
                    Assert.True(e.Right.Count == 0 ^ e.Left.Count == 0);
                    break;
                default:
                    Assert.NotEmpty(e.Right);
                    Assert.NotEmpty(e.Left);
                    break;
            }
        }

        Assert.Equal(level >= 3, Excerpts(level).Any(e => e.Beats == 3));
        Assert.Equal(SightReading.Keys(level).Count, Excerpts(level).Select(e => e.Key.Name).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Levels))]
    public void EveryMeasureIsFilledWithTheLevelsRhythms(int level)
    {
        foreach (var e in Excerpts(level))
        {
            foreach (var (hand, rhythms) in new[] { (e.Right, Melody: true), (e.Left, Melody: false) }
                .Where(h => h.Item1.Count > 0)
                .Select(h => (h.Item1, h.Melody || e.Right.Count == 0 ? SightReading.MelodyRhythms(level, e.Beats) : SightReading.BassRhythms(level, e.Beats))))
            {
                Assert.Equal(e.Measures * e.MeasureEighths, hand.Sum(n => n.Eighths));
                for (var m = 0; m < e.Measures; m++)
                {
                    var here = SightReading.InMeasure(hand, m, e.MeasureEighths).Select(x => x.Note.Eighths).ToList();
                    Assert.Equal(e.MeasureEighths, here.Sum());
                    if (m == e.Measures - 1)
                    {
                        Assert.Equal([e.MeasureEighths], here);
                    }
                    else
                    {
                        Assert.Contains(rhythms, r => r.SequenceEqual(here));
                    }
                }
            }
        }

        Assert.Equal(level >= 5, Excerpts(level).Any(e => e.Right.Concat(e.Left).Any(n => n.Eighths == 1)));
        Assert.Equal(level >= 3, Excerpts(level).Any(e => e.Right.Concat(e.Left).Any(n => n.Eighths is 3 or 6)));
    }

    [Theory]
    [MemberData(nameof(Levels))]
    public void TheMelodyMovesByTheLevelsStepsInOnePositionAndEndsOnTheTonic(int level)
    {
        foreach (var e in Excerpts(level))
        {
            var melody = e.Right.Count > 0 ? e.Right : e.Left;
            var octave = e.Right.Count > 0 ? 4 : 3;
            var degrees = melody.Select(n => Degree(e.Key, n, octave)).ToList();
            Assert.Equal(0, degrees[0]);
            Assert.Equal(0, degrees[^1]);
            Assert.InRange(degrees[^2], 1, SightReading.MaxMove(level));
            var at = 0;
            for (var i = 0; i < melody.Count; i++)
            {
                var m = at / e.MeasureEighths;
                if (i > 0 && m < e.Measures - 1)
                {
                    Assert.NotEqual(degrees[i - 1], degrees[i]);
                    Assert.True(Math.Abs(degrees[i] - degrees[i - 1]) <= SightReading.MaxMove(level));
                    Assert.InRange(degrees[i], SightReading.PositionBase(level, m), SightReading.PositionBase(level, m) + 4);
                }

                Assert.Equal(SightReading.Note(e.Key, degrees[i], octave, melody[i].Eighths), melody[i]);
                at += melody[i].Eighths;
            }
        }

        Assert.Equal(level == 6, Excerpts(level).Any(e => e.Right.Any(n => Degree(e.Key, n, 4) > 4)));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void TheLeftHandPlaysTonicAndDominantBelowAndEndsOnTheTonic(int level)
    {
        foreach (var e in Excerpts(level))
        {
            var tonic = SightReading.Note(e.Key, 0, 3, 1).Midi;
            var dominant = SightReading.Note(e.Key, -3, 3, 1).Midi;
            Assert.All(e.Left, n => Assert.Contains(n.Midi, new[] { tonic, dominant }));
            Assert.Equal(tonic, e.Left[^1].Midi);
            Assert.All(e.Left, n => Assert.True(n.Midi < e.Right.Min(r => r.Midi)));
        }
    }

    [Fact]
    public void NotesAreSpelledInTheKey()
    {
        Assert.Equal(new SightNote('B', -1, 4, 2), SightReading.Note(SightReading.F, 3, 4, 2));
        Assert.Equal(new SightNote('F', 1, 4, 2), SightReading.Note(SightReading.D, 2, 4, 2));
        Assert.Equal(new SightNote('D', 1, 5, 2), SightReading.Note(SightReading.EMinor, 6, 4, 2));
        Assert.Equal(new SightNote('C', 1, 5, 2), SightReading.Note(SightReading.DMinor, 6, 4, 2));
        Assert.Equal(new SightNote('F', 0, 3, 2), SightReading.Note(SightReading.BFlat, -3, 3, 2));
        Assert.Equal("B♭ major", SightReading.BFlat.Name);
        Assert.Equal("E minor", SightReading.EMinor.Name);
        Assert.Equal(70, new SightNote('B', -1, 4, 2).Midi);
    }

    [Fact]
    public void TheIdentityIsKeyMeterAndEachHandsPitchesAndLengths()
    {
        var e = new SightExcerpt(1, SightReading.C, 4, 60, 1, [new('C', 0, 4, 4), new('D', 0, 4, 4)], []);
        Assert.Equal("C major|4/4|R:60/4,62/4|L:", e.Identity);
        Assert.Equal(SightReading.Excerpt(5, new Random(3)).Identity, SightReading.Excerpt(5, new Random(3)).Identity);
        Assert.True(Excerpts(4).Select(x => x.Identity).Distinct().Count() > Seeds / 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => SightReading.Excerpt(0, new Random(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SightReading.Excerpt(7, new Random(1)));
    }

    [Fact]
    public void ANewExcerptDiffersFromTheNewestFiftySavedAndTheOneJustShown()
    {
        var shown = SightReading.Excerpt(1, new Random(7)).Identity;
        var saved = Enumerable.Range(0, 60).Select(i => SightReading.Excerpt(1, new Random(100 + i)))
            .Select((e, i) => Record(i, 1, 2, e.Identity)).ToList();
        var newest = saved.OrderByDescending(r => r.FinishedAt).Take(SightLevels.Unseen).Select(r => r.Identity).ToHashSet();
        for (var seed = 0; seed < 100; seed++)
        {
            var next = SightLevels.NewExcerpt(1, saved, shown, new Random(seed))!.Identity;
            Assert.NotEqual(shown, next);
            Assert.DoesNotContain(next, newest);
        }

    }

    [Fact]
    public void WhenEveryDrawWasSeenNoExcerptIsGivenAsUnseen()
    {
        // The only draw the tries allow is the one just shown: exhausted, never that seen excerpt.
        var one = SightReading.Excerpt(1, new Random(1));
        Assert.Null(SightLevels.NewExcerpt(1, [], one.Identity, new Random(1), tries: 1));

        // The draws bounded tries allow are all among the saved ones: exhausted as well.
        var draws = new Random(5);
        var saved = Enumerable.Range(0, 3).Select(i => Record(i, 1, 2, SightReading.Excerpt(1, draws).Identity)).ToList();
        Assert.Null(SightLevels.NewExcerpt(1, saved, null, new Random(5), tries: 3));

        // A Start over of another level, or one older than the saved excerpts, frees none of them.
        Assert.Null(SightLevels.NewExcerpt(1, saved, null, new Random(5), tries: 3, resetAt: SightData.Empty.StartOver(2, T0.AddHours(1)).ResetAt(1)));
        Assert.Null(SightLevels.NewExcerpt(1, saved, null, new Random(5), tries: 3, resetAt: T0.AddMinutes(-1)));

        // Whatever is given is unseen, also with few tries.
        var seen = saved.Select(r => r.Identity).ToHashSet();
        for (var seed = 0; seed < 200; seed++)
        {
            if (SightLevels.NewExcerpt(1, saved, null, new Random(seed), tries: 2) is { } e)
            {
                Assert.DoesNotContain(e.Identity, seen);
            }
        }
    }

    [Fact]
    public void TwoThreeStarResultsGoUpAndTwoLowGoDownAndAChangeStartsTheRunAgain()
    {
        Assert.Equal(SightLevel.Start, SightLevels.Of([]));
        Assert.Equal(new SightLevel(1, 1, 0), SightLevels.Of([Record(0, 1, 3)]));
        Assert.Equal(new SightLevel(2, 0, 0), SightLevels.Of([Record(0, 1, 3), Record(1, 1, 3)]));
        Assert.Equal(new SightLevel(1, 1, 0), SightLevels.Of([Record(0, 1, 3), Record(1, 1, 2), Record(2, 1, 3)]));
        Assert.Equal(new SightLevel(3, 0, 0), SightLevels.Of([Record(0, 4, 1), Record(1, 4, 0)]));
        Assert.Equal(new SightLevel(4, 0, 1), SightLevels.Of([Record(0, 4, 3), Record(1, 4, 1)]));
        Assert.Equal(new SightLevel(1, 0, 2), SightLevels.Of([Record(0, 1, 0), Record(1, 1, 1)]));
        Assert.Equal(new SightLevel(6, 2, 0), SightLevels.Of([Record(0, 6, 3), Record(1, 6, 3)]));
        // Records come in any order; a level change resets the run.
        Assert.Equal(new SightLevel(3, 1, 0), SightLevels.Of([Record(5, 3, 3), Record(1, 2, 3), Record(0, 2, 3)]));
        Assert.Equal(new SightLevel(3, 0, 0), SightLevels.After(new SightLevel(2, 1, 0), 3));
    }

    [Fact]
    public void ARecordsPercentIsRoundedAndHistoryShowsDateLevelStarsAndAccuracy()
    {
        Assert.Equal(90, Record(0, 2, 2).Percent);
        Assert.Equal(0, (Record(0, 2, 2) with { TotalEvents = 0, FirstTryEvents = 0, MissedEvents = 0 }).Percent);
        Assert.Equal(67, (Record(0, 2, 2) with { TotalEvents = 3, FirstTryEvents = 2, MissedEvents = 0 }).Percent);
        Assert.Matches("^\\d+ \\w+ 2027 · Level 2 · ★★☆ · 90%$", SightLevels.Line(Record(0, 2, 2)));
    }

    [Fact]
    public async Task RecordsAndTheMetronomeAreSavedNewestFirstAndBadRecordsAreDropped()
    {
        var path = Path.Combine(_dir, "sight-a.json");
        using (var store = new SightStore(path))
        {
            var empty = await store.LoadAsync();
            Assert.Empty(empty.Data.Records);
            Assert.True(empty.Data.Metronome);
            await store.AddAsync(Record(0, 1, 3, "first"));
            await store.AddAsync(Record(1, 1, 2, "second"));
            await store.SetMetronomeAsync(false);
            Assert.Throws<ArgumentException>(() => { _ = store.AddAsync(Record(2, 7, 3)); });
        }

        using (var reopened = new SightStore(path))
        {
            var data = (await reopened.LoadAsync()).Data;
            Assert.Equal(["second", "first"], data.Records.Select(r => r.Identity));
            Assert.False(data.Metronome);
            Assert.Equal(Record(0, 1, 3, "first"), data.Records[1]);
        }

        var text = File.ReadAllText(path);
        Assert.Contains("\"excerpts\":", text, StringComparison.Ordinal);
        Assert.Contains("\"meanOffsetMs\":15", text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace("\"stars\":2", "\"stars\":4", StringComparison.Ordinal));
        using (var dropped = new SightStore(path))
        {
            var state = await dropped.LoadAsync();
            Assert.Null(state.SetAsideAs);
            Assert.Equal(["first"], state.Data.Records.Select(r => r.Identity));
        }

        foreach (var bad in new[] { "{\"version\":2,\"excerpts\":[]}", "not json" })
        {
            File.WriteAllText(path, bad);
            using var store = new SightStore(path);
            var state = await store.LoadAsync();
            Assert.Empty(state.Data.Records);
            Assert.Equal("sight-a.json.unreadable", state.SetAsideAs);
            File.Delete(path + ".unreadable");
        }
    }

    [Theory]
    [InlineData("level", 0)]
    [InlineData("totalEvents", 1001)]
    [InlineData("firstTryEvents", 21)]
    [InlineData("missedEvents", 3)]
    [InlineData("wrongNotes", -1)]
    [InlineData("stars", -1)]
    public void ARecordOutOfRangeIsNotValid(string field, int value)
    {
        var text = SightFile.Encode(new SightData([Record(0, 1, 2)], true));
        var original = System.Text.RegularExpressions.Regex.Match(text, $"\"{field}\":-?\\d+").Value;
        Assert.Empty(SightFile.Decode(text.Replace(original, $"\"{field}\":{value}", StringComparison.Ordinal)).Records);
        Assert.Single(SightFile.Decode(text).Records);
        Assert.Empty(SightFile.Decode(text.Replace("\"identity\":\"x\"", "\"identity\":\"\"", StringComparison.Ordinal)).Records);
    }

    [Fact]
    public async Task DeletingAProfileDeletesOnlyItsSightReadingAndNoLateSaveBringsItBack()
    {
        using var profiles = new ProfileStore(_dir);
        await profiles.LoadAsync();
        var mia = (await profiles.CreateAsync("Mia", "🐱")).Profiles[^1];
        var leo = (await profiles.CreateAsync("Leo", "🐼")).Profiles[^1];
        Assert.Equal(5, new[] { profiles.SightReadingPath(mia), profiles.IntervalsPath(mia), profiles.EarPath(mia), profiles.DrillPath(mia), profiles.KeysPath(mia) }.Distinct().Count());
        using var miaSight = new SightStore(profiles.SightReadingPath(mia));
        using var leoSight = new SightStore(profiles.SightReadingPath(leo));
        await miaSight.AddAsync(Record(0, 1, 3, "m"));
        await leoSight.AddAsync(Record(0, 1, 3, "l"));

        await profiles.DeleteAsync(mia.Id);

        Assert.False(File.Exists(profiles.SightReadingPath(mia)));
        await Assert.ThrowsAsync<IOException>(() => miaSight.AddAsync(Record(1, 1, 2)));
        await Assert.ThrowsAsync<IOException>(() => miaSight.SetMetronomeAsync(false));
        Assert.False(File.Exists(profiles.SightReadingPath(mia)));
        Assert.Equal(["l"], (await leoSight.LoadAsync()).Data.Records.Select(r => r.Identity));
    }

    [Fact]
    public void UnsavedExcerptsCountUntilTheirWriteGoesThrough()
    {
        using var store = new SightStore(Path.Combine(_dir, "sight-u.json"));
        var saves = new PendingSaves();
        saves.Add(new PendingSightSave(store, Record(5, 1, 3, "new")));
        var all = saves.WithUnsaved(store, [Record(0, 1, 3, "old")]);
        Assert.Equal(["new", "old"], all.Select(r => r.Identity));
        Assert.Equal(new SightLevel(2, 0, 0), SightLevels.Of(all));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void TheMusicXmlHasTheKeyMeterTempoAndClefsAndRealVerovioGivesTheSameEvents(int level)
    {
        foreach (var seed in new[] { 1, 2, 3 })
        {
            var e = SightReading.Excerpt(level, new Random(seed));
            var xml = SightReading.MusicXml(e);
            Assert.Contains($"<fifths>{e.Key.Fifths}</fifths>", xml, StringComparison.Ordinal);
            Assert.Contains($"<beats>{e.Beats}</beats>", xml, StringComparison.Ordinal);
            Assert.Contains($"<sound tempo=\"{e.TempoBpm}\"/>", xml, StringComparison.Ordinal);
            Assert.Equal(e.Right.Count > 0 && e.Left.Count > 0, xml.Contains("<staves>2</staves>", StringComparison.Ordinal));
            Assert.Equal(e.Measures, xml.Split("<measure ").Length - 1);
            var performed = PerformanceScore.TryParse(xml);
            Assert.NotNull(performed);
            if (!VerovioTests.Init.Value)
            {
                continue;
            }

            using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
            var doc = ScoreDocument.Load(tk, xml, 1800);
            var events = doc.Timeline.ExpectedEvents(Hands.Both);
            var expected = SightReading.Events(e);
            Assert.Equal(expected.Select(x => string.Join(",", x.Pitches)), events.Select(x => string.Join(",", x.Pitches.Order())));
            Assert.Equal(expected.Select(x => x.Measure), events.Select(x => x.Measure));
            Assert.Equal(expected.Select(x => x.Quarter), events.Select(x => x.Quarter)); // the fake piano's script plays these times
            Assert.Equal(e.TempoBpm, doc.Timeline.Tempo);
        }
    }

    [Fact]
    public void AccidentalsAndBeamsAreWrittenWhereTheSignatureDoesNotGiveThePitch()
    {
        var e = new SightExcerpt(6, SightReading.DMinor, 4, 80, 1,
            [new('C', 1, 5, 1), new('C', 1, 5, 1), new('C', 1, 5, 2), new('B', -1, 4, 4)], []);
        var xml = SightReading.MusicXml(e);
        Assert.Equal(1, xml.Split("<accidental>sharp</accidental>").Length - 1);
        Assert.DoesNotContain("<accidental>flat</accidental>", xml, StringComparison.Ordinal);
        Assert.Contains("<beam number=\"1\">begin</beam>", xml, StringComparison.Ordinal);
        Assert.Contains("<beam number=\"1\">end</beam>", xml, StringComparison.Ordinal);
        Assert.Contains("<mode>minor</mode>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void StartWaitsForReadAndFailedReadAllowsNoSave()
    {
        var reads = new SightReads();
        var token = reads.Begin("mia");
        Assert.False(reads.Card([]).StartEnabled);
        Assert.Equal("Reading your sight-reading…", reads.Card([]).Text);

        Assert.True(reads.Fail(token, "mia"));
        var card = reads.Card([]);
        Assert.False(card.StartEnabled);
        Assert.True(card.RetryShown);
        Assert.True(card.RetryEnabled);
        Assert.False(reads.CanSave);
        Assert.Equal("Your sight-reading could not be read.", card.Text);

        var retry = reads.Begin("mia");
        Assert.False(reads.Card([]).RetryShown);
        Assert.True(reads.Succeeded(retry, "mia", SightData.Empty));
        Assert.True(reads.CanSave);
        Assert.Equal(new SightCard("Level 1 · a new excerpt to play at sight", true, false, false), reads.Card([]));
        Assert.Equal("★★☆ · Level 2", reads.Card([Record(1, 1, 3), Record(5, 2, 2)]).Text);
    }

    [Fact]
    public void LateReadForAnotherProfileOrOlderReadChangesNothing()
    {
        var reads = new SightReads();
        var mia = reads.Begin("mia");
        var leo = reads.Begin("leo");
        Assert.False(reads.Succeeded(mia, "leo", new SightData([Record(1, 3, 3)], true)));
        Assert.False(reads.Fail(mia, "leo"));
        Assert.False(reads.Loaded);
        Assert.False(reads.Failed);

        Assert.False(reads.Succeeded(leo, "mia", SightData.Empty));
        Assert.True(reads.Succeeded(leo, "leo", SightData.Empty));
        Assert.Empty(reads.Data.Records);
        Assert.False(reads.Fail(leo, "leo") && reads.CanSave);
    }

    [Fact]
    public async Task FailedReadNeverWritesTheFile()
    {
        var path = Path.Combine(_dir, "sight-busy.json");
        await File.WriteAllTextAsync(path, "{\"version\":1,\"records\":[]}");
        var before = await File.ReadAllBytesAsync(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            using var store = new SightStore(path);
            await Assert.ThrowsAnyAsync<IOException>(store.LoadAsync);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal([path], Directory.GetFiles(_dir, "sight-busy*"));
    }
    [Fact]
    public async Task StartOverClearsThatLevelOnlyThenDrawsAnUnseenExcerpt()
    {
        // Level 1 and level 2 are both exhausted for these bounded draws.
        var one = new Random(5);
        var two = new Random(6);
        var saved = Enumerable.Range(0, 3).Select(i => Record(i, 1, 2, SightReading.Excerpt(1, one).Identity))
            .Concat(Enumerable.Range(3, 3).Select(i => Record(i, 2, 2, SightReading.Excerpt(2, two).Identity))).ToList();
        var path = Path.Combine(_dir, "sight-over.json");
        await File.WriteAllTextAsync(path, SightFile.Encode(new SightData(saved, true)));
        using var store = new SightStore(path);
        var data = (await store.StartOverAsync(1, T0.AddMinutes(10))).Data;

        Assert.Equal(T0.AddMinutes(10), (await store.LoadAsync()).Data.ResetAt(1));
        Assert.Null(data.ResetAt(2));
        Assert.Equal(saved.Count, data.Records.Count); // History keeps them
        var fresh = SightLevels.NewExcerpt(1, data.Records, null, new Random(5), tries: 3, resetAt: data.ResetAt(1));
        Assert.NotNull(fresh);
        Assert.Null(SightLevels.NewExcerpt(2, data.Records, null, new Random(6), tries: 3, resetAt: data.ResetAt(2)));

        // An excerpt saved at level 1 after the Start over is seen again; the one just shown stays excluded.
        var after = data.Records.Append(Record(20, 1, 2, fresh!.Identity)).ToList();
        for (var seed = 0; seed < 100; seed++)
        {
            var next = SightLevels.NewExcerpt(1, after, saved[0].Identity, new Random(seed), resetAt: data.ResetAt(1));
            Assert.NotNull(next);
            Assert.NotEqual(fresh.Identity, next.Identity);
            Assert.NotEqual(saved[0].Identity, next.Identity);
        }
    }

    [Fact]
    public void StartOverAndChosenLevelRoundTripAndBadLevelsAreDropped()
    {
        var data = SightData.Empty.StartOver(2, T0).StartOver(2, T0.AddHours(1)).StartOver(4, T0) with { Chosen = new SightChoice(3, T0) };
        var back = SightFile.Decode(SightFile.Encode(data));
        Assert.Equal(T0.AddHours(1), back.ResetAt(2));
        Assert.Equal(T0, back.ResetAt(4));
        Assert.Null(back.ResetAt(1));
        Assert.Equal(new SightChoice(3, T0), back.Chosen);

        var bad = SightFile.Decode(
            """{"version":1,"excerpts":[],"metronome":true,"resets":[{"level":0,"at":"2027-01-10T18:00:00+00:00"},{"level":7,"at":"2027-01-10T18:00:00+00:00"}],"chosen":{"level":9,"at":"2027-01-10T18:00:00+00:00"}}""");
        Assert.Empty(bad.Resets);
        Assert.Null(bad.Chosen);
    }
    [Fact]
    public async Task ChangeLevelIsSavedResetsTheRunAndAdaptingGoesOnFromThere()
    {
        // One 3-star result at level 2 before the change does not count toward the run at the chosen level.
        var records = new List<SightRecord> { Record(0, 2, 3), Record(1, 2, 3), Record(2, 3, 3) };
        Assert.Equal(new SightLevel(3, 1, 0), SightLevels.Of(records));

        var path = Path.Combine(_dir, "sight-level.json");
        await File.WriteAllTextAsync(path, SightFile.Encode(new SightData(records, false)));
        using var store = new SightStore(path);
        await store.ChooseLevelAsync(5, T0.AddMinutes(5));
        var data = (await store.LoadAsync()).Data;
        Assert.Equal(new SightChoice(5, T0.AddMinutes(5)), data.Chosen);
        Assert.False(data.Metronome);
        Assert.Equal(new SightLevel(5, 0, 0), SightLevels.Of(data.Records, data.Chosen));

        var later = data.Records.Append(Record(6, 5, 3)).ToList();
        Assert.Equal(new SightLevel(5, 1, 0), SightLevels.Of(later, data.Chosen));
        Assert.Equal(new SightLevel(6, 0, 0), SightLevels.Of([.. later, Record(7, 5, 3)], data.Chosen));
        Assert.Equal(new SightLevel(4, 0, 0), SightLevels.Of([.. data.Records, Record(6, 5, 1), Record(7, 5, 0)], data.Chosen));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ChooseLevelAsync(7, T0));
    }
    /// <summary>The scale degree of <paramref name="n"/> above the tonic in <paramref name="octave"/>, from its letter.</summary>
    private static int Degree(SightKey key, SightNote n, int octave) =>
        ("CDEFGAB".IndexOf(n.Step, StringComparison.Ordinal) + (7 * n.Octave)) - ("CDEFGAB".IndexOf(key.Step, StringComparison.Ordinal) + (7 * octave));
}

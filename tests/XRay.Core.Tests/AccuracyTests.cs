using XRay.Core.Accuracy;
using XRay.Core.Media;
using XRay.Core.Models;

namespace XRay.Core.Tests;

public class AccuracyTests
{
    private static readonly LabelledPerson[] _cast = [new(1, "Ann"), new(2, "Bob"), new(3, "Cy", HasPortrait: false)];

    [Fact]
    public void ReadsCastlineLabels()
    {
        var labels = LabelFile.Parse(
        [
            "# castline-labels v1",
            "# item=0d39423e2f3a5752578fbae6c45a2ba0 title=A film interval=10",
            "# cast 1 = Ann Lee (Twin / Other twin (voice)) = 829870acfda1f46d24aa3214ef071e24",
            "# cast 2 = Bob Ray (Guest) = a7ea82c73f38ded4c32af95ab00a8ddd [no headshot]",
            "time,hms,personIds,notes,hinted",
            "750,00:12:30,1;2,,1",
            "760,00:12:40,-,,",
            "770,00:12:50,?,\"Two, one \"\"hidden\"\"\",",
            "780,00:13:00,829870acfda1f46d24aa3214ef071e24;?,,",
            "790,00:13:10,,,"
        ]);

        Assert.Equal(new LabelledPerson(1, "Ann Lee", "Twin / Other twin (voice)", "829870acfda1f46d24aa3214ef071e24"), labels.Cast[0]);
        Assert.Equal(("Bob Ray", false), (labels.Cast[1].Name, labels.Cast[1].HasPortrait));
        Assert.Equal(
            [LabelState.People, LabelState.Nobody, LabelState.Unsure, LabelState.People, LabelState.Empty],
            labels.Samples.Select(s => s.State));
        Assert.Equal([1, 2], labels.Samples[0].People);
        Assert.True(labels.Samples[0].Hinted);
        Assert.Equal("Two, one \"hidden\"", labels.Samples[2].Notes);
        Assert.Equal([1], labels.Samples[3].People);
        Assert.True(labels.Samples[3].Unidentified);
    }

    [Fact]
    public void SavesWhatItRead()
    {
        var labels = new LabelFile(
            [new(1, "Ann"), new(2, "Bob", "Guest", "a7ea82c73f38ded4c32af95ab00a8ddd", false)],
            [new(12.5, LabelState.People, [1, 2], true, "a, \"b\"\nc", true), new(20, LabelState.Nobody), new(30, LabelState.Unsure), new(40)])
        {
            Duration = 100.25,
            OtherComments = ["# hello"]
        };

        var text = labels.Format();
        var again = LabelFile.Parse(text.Split('\n'));

        Assert.Equal(text, again.Format());
        Assert.Equal(labels.Cast, again.Cast);
        Assert.Equal(100.25, again.Duration);
        Assert.Equal("a, \"b\" c", again.Samples[0].Notes);
        Assert.Equal([1, 2], again.Samples[0].People);
    }

    [Theory]
    [InlineData("time,personIds", "10,9")]
    [InlineData("time,personIds", "soon,1")]
    [InlineData("when,who", "10,1")]
    public void RejectsNonsense(string header, string row)
        => Assert.Throws<InvalidDataException>(() => LabelFile.Parse(["# cast 1 = Ann", header, row]));

    [Fact]
    public void PicksDifferentTimesInsideTheTitle()
    {
        var times = LabelFile.PickSamples(60.4, 40, new Random(1)).Select(s => s.Time).ToList();

        Assert.Equal(40, times.Distinct().Count());
        Assert.Equal(times.Order(), times);
        Assert.All(times, time => Assert.InRange(time, 0, 59));
        Assert.Equal(9, LabelFile.PickSamples(10, 40, new Random(1)).Count);
    }

    [Fact]
    public void CountsRightWrongAndMissed()
    {
        var document = Document([(0, 0.9, 10, 20), (1, 0.9, 10, 20), (1, 0.1, 30, 40)]);

        var faces = AccuracyCheck.Measure(
            document,
            _cast,
            [
                new(15, LabelState.People, [1, 3]), // Ann right, Bob wrong, Cy missed but has no portrait
                new(35, LabelState.People, [2]), // too unsure to be shown
                new(16, LabelState.Unsure),
                new(17)
            ],
            0.4).Faces;

        Assert.Equal(1, faces.Right);
        Assert.Equal([new Mistake(15, "Bob")], faces.Wrong);
        Assert.Equal([new Mistake(15, "Cy", false), new Mistake(35, "Bob")], faces.Missed);
        Assert.Equal((0.5, 1 / 3.0, 0.5), (faces.Precision, faces.Recall, faces.FindableRecall));
    }

    [Fact]
    public void AnUnidentifiedFaceMayBeWhoeverWasNamed()
    {
        var report = AccuracyCheck.Measure(
            Document([(0, 0.9, 10, 20), (1, 0.9, 10, 20)]),
            _cast,
            [new(15, LabelState.People, [1], Unidentified: true)],
            0.4);

        Assert.Equal((1, 0, 1), (report.Faces.Right, report.Faces.Wrong.Count, report.Faces.Unjudged));
    }

    [Fact]
    public void KeepsTheListApartFromFaces()
    {
        // Ann has left, but viewers still see her name.
        var report = AccuracyCheck.Measure(Document([(0, 0.9, 10, 20)]), _cast, [new(25, LabelState.Nobody)], 0.4);

        Assert.Empty(report.Faces.Wrong);
        Assert.Null(report.Faces.Precision);
        Assert.Equal([new Mistake(25, "Ann")], report.Listed.Wrong);
    }

    [Fact]
    public void TellsNamesakesApartByTheirIds()
    {
        var (first, second) = ("829870acfda1f46d24aa3214ef071e24", "a7ea82c73f38ded4c32af95ab00a8ddd");
        var document = Document([(0, 0.9, 10, 20)]) with { People = [new XRayPerson(0, "Ann", null, null, second)] };

        var report = AccuracyCheck.Measure(
            document,
            [new(1, "Ann", JellyfinId: first), new(2, "Ann", JellyfinId: second)],
            [new(15, LabelState.People, [2])],
            0.4);

        Assert.Equal((1, 0), (report.Faces.Right, report.Faces.Wrong.Count));
    }

    private static XRayDocument Document((int Person, double Confidence, double Start, double End)[] clusters) => new()
    {
        GeneratedAt = DateTimeOffset.UnixEpoch,
        Duration = 100,
        Media = new MediaFingerprint(1, DateTime.UnixEpoch),
        People = [new(0, "Ann", null, null, null), new(1, "bob", null, null, null)],
        Scenes = [new TimeRange(0, 100)],
        Clusters = clusters.Select((c, i) => new XRayCluster(i, c.Person, c.Confidence, 0.5, [], [new TimeRange(c.Start, c.End)])).ToList()
    };
}

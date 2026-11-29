using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>"Ändra även på": only what was changed in Redigera larm is copied, and each row says what it would do.</summary>
public class AlarmFieldEditTests
{
    private static Alarm A(string severity = "Hög", string? description = "Kontrollera fläkten", bool ack = false)
        => new(1, "Temperatur för hög", "M200.4", severity, description, 10, DateTime.UtcNow, null, 5, ack);

    [Fact]
    public void Nothing_changed_copies_nothing()
    {
        var edit = AlarmFieldEdit.From(A(), "Hög", false, "  Kontrollera fläkten ");
        Assert.False(edit.Any);
        Assert.Empty(edit.ChangesFor(A("Låg")));
    }

    [Fact]
    public void Only_the_changed_fields_go_in_the_request()
    {
        var edit = AlarmFieldEdit.From(A(), "Kritisk", false, "Kontrollera fläkten");
        var request = edit.ToRequest([2, 3]);
        Assert.Equal(("Kritisk", (bool?)null, false, (string?)null), (request.Severity, request.IsAcknowledgeOnly, request.CopyDescription, request.Description));
        Assert.Equal([2, 3], request.AlarmIds);

        // A cleared description is a change too, copied as none.
        request = AlarmFieldEdit.From(A(), "Hög", true, "  ").ToRequest([2]);
        Assert.Equal(((string?)null, (bool?)true, true, (string?)null), (request.Severity, request.IsAcknowledgeOnly, request.CopyDescription, request.Description));
    }

    [Fact]
    public void Each_row_says_what_changes_or_that_it_already_has_it()
    {
        var edit = AlarmFieldEdit.From(A(), "Kritisk", true, "Byt filter");

        Assert.Equal(
            [new FieldChange("Prioritet Hög → Kritisk", true), new FieldChange("Kvitteringslarm av → på", true), new FieldChange("Beskrivning ändras", true)],
            edit.ChangesFor(A()));
        Assert.Equal(
            [new FieldChange("Prioritet redan Kritisk", false), new FieldChange("Kvitteringslarm redan på", false), new FieldChange("Beskrivning redan densamma", false)],
            edit.ChangesFor(A("Kritisk", " Byt filter", true)));

        var cleared = AlarmFieldEdit.From(A(), "Hög", false, null);
        Assert.Equal([new FieldChange("Beskrivningen tas bort", true)], cleared.ChangesFor(A()));
        Assert.Equal([new FieldChange("Beskrivning redan tom", false)], cleared.ChangesFor(A(description: null)));
    }

    [Fact]
    public void Units_are_joined_the_Swedish_way()
    {
        Assert.Equal("", AlarmFieldEdit.JoinSwedish([]));
        Assert.Equal("T101", AlarmFieldEdit.JoinSwedish(["T101"]));
        Assert.Equal("T101 och T102", AlarmFieldEdit.JoinSwedish(["T101", "T102"]));
        Assert.Equal("T102, T101 och T103", AlarmFieldEdit.JoinSwedish(["T102", "T101", "T103"]));
    }
}

using System.Text.Json.Nodes;
using CsVideoEditing.Edl;

namespace CsVideoEditing.Tests;

public class EdlSerializationTests
{
    [Fact]
    public void Valid_fixture_deserializes_with_expected_values()
    {
        var edl = EdlJson.Deserialize<EdlDoc>(TestUtils.ReadFixture("edl-valid-1.json"));
        Assert.Equal(3, edl.Version);
        Assert.Equal(1920, edl.Output.Width);
        Assert.Equal(2, edl.Sources.Count);
        Assert.Equal(10000, edl.Sources[0].DurationMs);
        Assert.Equal("mp4", edl.Sources[0].Type);
        Assert.Equal(2, edl.Clips.Count);
        Assert.Equal(3500, edl.Clips[0].KillEvents[0].Ms);
        Assert.Equal("k-dddd4444", edl.Clips[0].KillEvents[0].Id);
        Assert.Equal(0.25, edl.Clips[0].SpeedSegments[1].Rate);
        Assert.Equal(400, edl.Transitions[0].DurationMs);
        Assert.Equal("c-cccc3333", edl.Transitions[0].BetweenClipIds[0]);
        Assert.Equal("audio/bgm.mp3", edl.Audio.MusicPath);
        Assert.True(edl.Audio.Ducking);
        Assert.Equal("示例工程", edl.Meta.Name);
    }

    [Fact]
    public void Round_trip_is_semantically_equal()
    {
        var original = TestUtils.ReadFixture("edl-valid-1.json");
        var edl = EdlJson.Deserialize<EdlDoc>(original);
        var serialized = EdlJson.Serialize(edl);
        TestUtils.AssertJsonSemanticallyEqual(original, serialized);
    }

    [Fact]
    public void Serializes_camel_case_and_skips_nulls()
    {
        var edl = EdlJson.Deserialize<EdlDoc>(TestUtils.ReadFixture("edl-valid-1.json"));
        var json = EdlJson.Serialize(edl);
        Assert.Contains("\"speedSegments\"", json);
        Assert.DoesNotContain("\"SpeedSegments\"", json);
        var node = JsonNode.Parse(json)!.AsObject();
        var clip = node["clips"]!.AsArray()[0]!.AsObject();
        Assert.False(clip.ContainsKey("pov")); // null 被忽略
    }

    [Fact]
    public void Empty_edl_defaults_are_valid_shape()
    {
        var output = new OutputSettings(1920, 1080, 60);
        var now = DateTimeOffset.Now.ToString("o");
        var empty = new EdlDoc(1, output, new EdlMeta("空工程", now, now));
        var json = EdlJson.Serialize(empty);
        var back = EdlJson.Deserialize<EdlDoc>(json);
        Assert.Empty(back.Sources);
        Assert.Empty(back.Clips);
        Assert.Equal(0.3, back.Audio.GameVolume);
        Assert.Equal(0.9, back.Audio.MusicVolume);
        Assert.True(back.Audio.Ducking);
        Assert.Equal(60, back.Output.Fps);
    }
}
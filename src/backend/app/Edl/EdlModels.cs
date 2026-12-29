namespace CsVideoEditing.Edl;

/// <summary>EDL 常量（01-EDL规范 §2）。禁止改名字符串。</summary>
public static class EdlConstants
{
    public static readonly string[] SourceTypes = ["demo", "mp4"];
    public static readonly string[] PovModes = ["in-eye", "victim", "director"];
    public static readonly string[] ClipStatuses = ["needs_record", "recording", "ready", "failed"];
    public static readonly string[] TransitionTypes = ["fade", "wipeleft", "slideup", "circleopen", "pixelize", "fadewhite"];
    public static readonly int[] RecordFpsAllowed = [60, 120, 240, 300];
}

public record Player(string Steamid, string Name);

public record Source(string Id, string Type, string Path)
{
    public double? DurationMs { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? Fps { get; init; }
    public string? ProxyPath { get; init; }
    public int? Tickrate { get; init; }
    public string? Map { get; init; }
    public List<Player>? Players { get; init; }
}

public record SpeedSegment(double Rate)
{
    public long[]? TickRange { get; init; }
    public double[]? MsRange { get; init; }
    public int? RecordFps { get; init; }
}

public record KillEvent(string Id)
{
    public long? Tick { get; init; }
    public double? Ms { get; init; }
    public string? AttackerSteamid { get; init; }
    public string? VictimSteamid { get; init; }
    public string? Weapon { get; init; }
    public bool? Headshot { get; init; }
    public bool? Noscope { get; init; }
    public bool? ThroughSmoke { get; init; }
    public string? Label { get; init; }
}

public record Pov(string PlayerSteamid, string Mode);

public record ClipMedia(string Status)
{
    public string? MediaPath { get; init; }
    public string? ProxyPath { get; init; }
    public string? AudioPath { get; init; }
    public int? RecordedEdlVersion { get; init; }
}

public record Clip(string Id, string SourceId, int Order)
{
    public long? TickStart { get; init; }
    public long? TickEnd { get; init; }
    public double? MsStart { get; init; }
    public double? MsEnd { get; init; }
    public Pov? Pov { get; init; }
    public List<SpeedSegment> SpeedSegments { get; init; } = [];
    public List<KillEvent> KillEvents { get; init; } = [];
    public ClipMedia Media { get; init; } = new("needs_record");
}

public record Transition(string Type, double DurationMs)
{
    public string[] BetweenClipIds { get; init; } = [];
}

public record AudioSettings
{
    public string? MusicPath { get; init; }
    public double MusicOffsetMs { get; init; }
    public List<double> Beats { get; init; } = [];
    public double GameVolume { get; init; } = 0.3;
    public double MusicVolume { get; init; } = 0.9;
    public bool Ducking { get; init; } = true;
}

public record Overlay(string Type, string ClipId, double Intensity);

public record OutputSettings(int Width, int Height, int Fps);

public record EdlMeta(string Name, string CreatedAt, string UpdatedAt);

public record EdlDoc(int Version, OutputSettings Output, EdlMeta Meta)
{
    public List<Source> Sources { get; init; } = [];
    public List<Clip> Clips { get; init; } = [];
    public List<Transition> Transitions { get; init; } = [];
    public AudioSettings Audio { get; init; } = new();
    public List<Overlay> Overlays { get; init; } = [];
}
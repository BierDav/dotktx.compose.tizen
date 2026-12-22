using System;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>A backend whose video shows on a plane the UI can place (the TV's video plane).</summary>
public interface IVideoPlane
{
    /// <summary>Shows the video in this window-pixel rectangle.</summary>
    void SetVideoBounds(int x, int y, int width, int height);

    /// <summary>Shows the video over the whole window, letterboxed.</summary>
    void FillWindow();

    void SetVideoVisible(bool visible);
}

/// <summary>
/// Where players come from: the host app registers the TV's backend once its window exists
/// (<c>MediaBackends.Factory = () => TizenMediaBackend.ForWindow(window)</c>); tests register a fake.
/// </summary>
public static class MediaBackends
{
    public static Func<IMediaBackend>? Factory { get; set; }

    /// <summary>A player service on a new backend from <see cref="Factory"/>.</summary>
    public static PlayerService CreateService() =>
        new((Factory ?? throw new InvalidOperationException("No media backend registered: set MediaBackends.Factory"))());

    /// <summary>Registers <see cref="FakeMediaBackend"/>: for runs off the TV.</summary>
    public static void UseFake() => Factory = () => new FakeMediaBackend();
}

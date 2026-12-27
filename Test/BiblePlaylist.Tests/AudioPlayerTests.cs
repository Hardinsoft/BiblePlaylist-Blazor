using System.Linq;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor.Services;
using Xunit;

namespace BiblePlaylist.Tests;

/// <summary>
/// #112: on the Parse page, clicking a verse's Play button calls
/// PlayAudioSegment (installing the stop-at-verse-end handler) and only
/// then flips HasPlayed. That flip must not make AudioPlayer reload the
/// full chapter over the verse segment, or the verse plays straight past
/// its end and the main player can no longer be used to continue from
/// where the verse paused.
/// </summary>
public class AudioPlayerTests : Bunit.TestContext
{
    private readonly RecordingJSRuntime _jsRuntime = new();

    public AudioPlayerTests()
    {
        Services.AddMudBlazorDialog();
        Services.AddMudServices();
        Services.AddSingleton<IJSRuntime>(_jsRuntime);
    }

    [Fact]
    public void HasPlayedFlip_SameSource_DoesNotReloadTrack()
    {
        var cut = RenderComponent<BiblePlaylist.Client.Shared.AudioPlayer>(parameters => parameters
            .Add(p => p.PlayerId, "fullChapterAudioPlayer")
            .Add(p => p.SourceUrl, "http://localhost/01-Genesis-01.mp3")
            .Add(p => p.HasPlayed, false));
        _jsRuntime.Invocations.Clear();

        // The verse-play flow: PlayAudioSegment already ran, now HasPlayed flips.
        cut.SetParametersAndRender(parameters => parameters
            .Add(p => p.HasPlayed, true));

        Assert.DoesNotContain(_jsRuntime.Invocations,
            i => i.Method == "loadAudioFile" || i.Method == "PlayAudioSegment");
    }

    [Fact]
    public void SourceChange_WhileHasPlayed_LoadsNewTrack()
    {
        var cut = RenderComponent<BiblePlaylist.Client.Shared.AudioPlayer>(parameters => parameters
            .Add(p => p.PlayerId, "fullChapterAudioPlayer")
            .Add(p => p.SourceUrl, "http://localhost/01-Genesis-01.mp3")
            .Add(p => p.HasPlayed, true));
        _jsRuntime.Invocations.Clear();

        cut.SetParametersAndRender(parameters => parameters
            .Add(p => p.SourceUrl, "http://localhost/01-Genesis-02.mp3"));

        var load = _jsRuntime.Invocations.Single(i => i.Method == "loadAudioFile");
        Assert.Equal("http://localhost/01-Genesis-02.mp3", load.Args[2]);
    }
}

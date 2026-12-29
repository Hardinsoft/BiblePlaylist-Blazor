using BiblePlaylist.Shared.Bible;
using BiblePlaylist.Shared.Data;
using BiblePlaylist.Shared.Playlist;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace BiblePlaylist.Tests
{
    /// <summary>
    /// #27: library saves must not upload segment verse arrays, while the
    /// inflate response must keep them. Segment.Verses carries only
    /// Newtonsoft's [JsonIgnore]; the client PUTs with System.Text.Json,
    /// so LibraryJson.SaveOptions strips Verses on the save path. Adding
    /// System.Text.Json's [JsonIgnore] to the property instead would
    /// strip Verses from the /playlist/inflate response (serialized by
    /// ASP.NET with System.Text.Json) and break playback.
    /// </summary>
    public class LibraryJsonTests
    {
        private static Library LibraryWithPopulatedVerses() => new Library
        {
            Code = "library_test",
            Playlists = new List<Playlist>
            {
                new Playlist
                {
                    Key = "test-key",
                    Name = "Test Playlist",
                    BookChapters = new List<BookChapter>
                    {
                        new BookChapter
                        {
                            BookNumber = 43,
                            ChapterNumber = 1,
                            BookName = "John",
                            ChapterAudioUrl = "43-John-01.mp3",
                            Segments = new List<Segment>
                            {
                                new Segment
                                {
                                    Id = 1,
                                    VerseStart = 1,
                                    VerseEnd = 2,
                                    IntroText = "Intro",
                                    Verses = new List<Verse>
                                    {
                                        new Verse { Number = 1, Html = "Verse one text.", AudioStart = 0m, AudioEnd = 10m },
                                        new Verse { Number = 2, Html = "Verse two text.", AudioStart = 10m, AudioEnd = 20m }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        };

        [Fact]
        public void SaveOptions_StripsSegmentVerses_ButKeepsSegmentData()
        {
            var json = JsonSerializer.Serialize(LibraryWithPopulatedVerses(), LibraryJson.SaveOptions);

            Assert.DoesNotContain("verses", json);
            Assert.DoesNotContain("Verse one text.", json);
            // The segment itself survives intact.
            Assert.Contains("\"id\":1", json);
            Assert.Contains("\"verseStart\":1", json);
            Assert.Contains("\"verseEnd\":2", json);
            Assert.Contains("\"introText\":\"Intro\"", json);
        }

        [Fact]
        public void DefaultSystemTextJson_StillSerializesVerses_ForInflate()
        {
            var segment = LibraryWithPopulatedVerses().Playlists[0].BookChapters[0].Segments[0];

            var json = JsonSerializer.Serialize(segment, new JsonSerializerOptions(JsonSerializerDefaults.Web));

            Assert.Contains("\"verses\"", json);
            Assert.Contains("Verse one text.", json);
        }

        [Fact]
        public void Newtonsoft_StillStripsVerses_ForStorage()
        {
            var segment = LibraryWithPopulatedVerses().Playlists[0].BookChapters[0].Segments[0];

            var json = Newtonsoft.Json.JsonConvert.SerializeObject(segment);

            Assert.DoesNotContain("Verses", json);
            Assert.DoesNotContain("Verse one text.", json);
        }
    }
}

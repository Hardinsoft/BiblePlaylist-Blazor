using BiblePlaylist.Client.Services;
using BiblePlaylist.Shared.Bible;
using BiblePlaylist.Shared.Data;
using BiblePlaylist.Shared.Playlist;
using Blazored.LocalStorage;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace BiblePlaylist.Tests
{
    /// <summary>
    /// #51 Phase 1: local-first library storage. Local copy is
    /// authoritative; first run seeds from the server; saves write
    /// local first and dual-write a server backup best-effort.
    /// </summary>
    public class LibraryStoreTests
    {
        private sealed class StubHandler : HttpMessageHandler
        {
            public List<(string Method, string Url, string Body)> Requests { get; } = new();
            public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } =
                _ => new HttpResponseMessage(HttpStatusCode.OK);

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                Requests.Add((request.Method.Method, request.RequestUri!.ToString(), body));
                return Respond(request);
            }
        }

        private static Library SampleLibrary(string playlistName = "Seeded Playlist") => new Library
        {
            Key = "lib-key",
            Code = LibraryStore.DefaultLibraryCode,
            Playlists = new List<Playlist>
            {
                new Playlist
                {
                    Key = "pl-key",
                    Name = playlistName,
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
                                    Verses = new List<Verse>
                                    {
                                        new Verse { Number = 1, Html = "Verse one text.", AudioStart = 0m, AudioEnd = 10m }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        };

        private static (LibraryStore Store, Dictionary<string, string> Local, StubHandler Handler) Create(
            Func<HttpRequestMessage, HttpResponseMessage>? respond = null)
        {
            var local = new Dictionary<string, string>();
            var storage = new Mock<ILocalStorageService>();
            storage.Setup(s => s.GetItemAsStringAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, CancellationToken _) =>
                    local.TryGetValue(key, out var value) ? value : null);
            storage.Setup(s => s.SetItemAsStringAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string key, string value, CancellationToken _) =>
                {
                    local[key] = value;
                    return ValueTask.CompletedTask;
                });

            var handler = new StubHandler();
            if (respond != null)
                handler.Respond = respond;
            var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
            var store = new LibraryStore(http, storage.Object, NullLogger<LibraryStore>.Instance);
            return (store, local, handler);
        }

        private static HttpResponseMessage JsonOk(object value) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonConvert.SerializeObject(value), Encoding.UTF8, "application/json")
        };

        [Fact]
        public async Task Load_FirstRun_SeedsFromServer_AndPersistsLocally()
        {
            var (store, local, handler) = Create(_ => JsonOk(SampleLibrary()));

            var library = await store.LoadAsync();

            Assert.Equal("Seeded Playlist", library.Playlists[0].Name);
            Assert.Contains(handler.Requests, r => r.Method == "GET" && r.Url.Contains("library?key="));
            Assert.True(local.ContainsKey(LibraryStore.StorageKey));
            // Persisted envelope carries no verse arrays (#27).
            Assert.DoesNotContain("Verse one text.", local[LibraryStore.StorageKey]);
        }

        [Fact]
        public async Task Load_LocalCopyPresent_NeverTouchesNetwork()
        {
            var (store, local, handler) = Create(_ => JsonOk(SampleLibrary("Server Playlist")));
            await store.SaveAsync(SampleLibrary("Local Playlist"));
            handler.Requests.Clear();

            var library = await store.LoadAsync();

            Assert.Equal("Local Playlist", library.Playlists[0].Name);
            Assert.Empty(handler.Requests);
            Assert.True(local.ContainsKey(LibraryStore.StorageKey));
        }

        [Fact]
        public async Task Save_WritesLocalStripped_AndDualWritesServerBackup()
        {
            var (store, local, handler) = Create();

            var result = await store.SaveAsync(SampleLibrary());

            Assert.True(result.LocalSaved);
            Assert.True(result.ServerSaved);
            Assert.DoesNotContain("verses", local[LibraryStore.StorageKey]);
            var put = Assert.Single(handler.Requests, r => r.Method == "PUT");
            Assert.DoesNotContain("verses", put.Body);
            Assert.Contains("Seeded Playlist", put.Body);
        }

        [Fact]
        public async Task Save_ServerBackupFails_LocalSaveStillSucceeds()
        {
            var (store, local, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

            var result = await store.SaveAsync(SampleLibrary());

            Assert.True(result.LocalSaved);
            Assert.False(result.ServerSaved);
            Assert.True(local.ContainsKey(LibraryStore.StorageKey));
        }

        [Fact]
        public async Task Load_CorruptLocalData_ReseedsFromServer()
        {
            var (store, local, _) = Create(_ => JsonOk(SampleLibrary()));
            local[LibraryStore.StorageKey] = "{not json";

            var library = await store.LoadAsync();

            Assert.Equal("Seeded Playlist", library.Playlists[0].Name);
        }

        [Fact]
        public async Task Load_OfflineFirstRun_ReturnsEmpty_AndDoesNotPersist()
        {
            var (store, local, _) = Create(_ => throw new HttpRequestException("offline"));

            var library = await store.LoadAsync();

            Assert.Empty(library.Playlists);
            Assert.False(local.ContainsKey(LibraryStore.StorageKey));
        }
    }
}

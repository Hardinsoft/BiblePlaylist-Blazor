using BiblePlaylist.Shared.Data;
using Blazored.LocalStorage;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace BiblePlaylist.Client.Services
{
    /// <summary>
    /// Outcome of a library save (#51 Phase 1). The local copy is
    /// authoritative: a save succeeds when the local write succeeds,
    /// even if the server backup write fails (offline, server down).
    /// </summary>
    public record LibrarySaveResult(bool LocalSaved, bool ServerSaved);

    /// <summary>
    /// Local-first playlist storage (#51 Phase 1).
    ///
    /// Playlists live in browser local storage and the app works fully
    /// with no sign-in. On first run (nothing stored locally yet) the
    /// library is seeded from the server file so existing playlists
    /// carry over; from then on the local copy is authoritative and
    /// loads never touch the network. Every save writes local first,
    /// then dual-writes to the server as a backup (last-write-wins)
    /// until optional accounts replace that in a later phase — so
    /// other devices do not go stale in the meantime, and a failed
    /// backup write never loses the local save.
    /// </summary>
    public interface ILibraryStore
    {
        /// <summary>
        /// Load the library: local copy if present, otherwise seed
        /// from the server (using <paramref name="libraryCode"/> when
        /// given) and persist locally. If neither is available
        /// (offline first run), returns an empty library without
        /// persisting it, so a later online load can still seed.
        /// </summary>
        Task<Library> LoadAsync(string? libraryCode = null);

        /// <summary>
        /// Save the library locally (authoritative), then best-effort
        /// dual-write to the server backup. Segment verses are
        /// stripped from both payloads (#27).
        /// </summary>
        Task<LibrarySaveResult> SaveAsync(Library library);
    }

    public class LibraryStore : ILibraryStore
    {
        /// <summary>Local storage key for the versioned library envelope.</summary>
        public const string StorageKey = "bibleplaylist_library_v1";

        /// <summary>
        /// Server library seeded on first run. This is the existing
        /// anonymous library; optional accounts (later #51 phase)
        /// replace this with a per-user identity.
        /// </summary>
        public const string DefaultLibraryCode = "library_greg_hardin_live_com";

        private const int CurrentSchemaVersion = 1;

        private readonly HttpClient _http;
        private readonly ILocalStorageService _localStorage;
        private readonly ILogger<LibraryStore> _logger;

        public LibraryStore(HttpClient http, ILocalStorageService localStorage, ILogger<LibraryStore> logger)
        {
            _http = http;
            _localStorage = localStorage;
            _logger = logger;
        }

        // Versioned envelope so the stored shape can evolve without
        // stranding existing local libraries.
        private sealed class Envelope
        {
            public int SchemaVersion { get; set; }
            public DateTimeOffset SavedAtUtc { get; set; }
            public Library? Library { get; set; }
        }

        public async Task<Library> LoadAsync(string? libraryCode = null)
        {
            var local = await LoadLocalAsync();
            if (local != null)
            {
                local.EnsureSegmentIds();
                return local;
            }

            var seeded = await SeedFromServerAsync(libraryCode);
            if (seeded != null)
            {
                seeded.EnsureSegmentIds();
                await SaveLocalAsync(seeded);
                return seeded;
            }

            // Offline first run: hand back an empty library but do not
            // persist it — persisting would block seeding forever.
            return new Library { Code = libraryCode ?? DefaultLibraryCode };
        }

        public async Task<LibrarySaveResult> SaveAsync(Library library)
        {
            var localSaved = await SaveLocalAsync(library);
            var serverSaved = await SaveServerBackupAsync(library);
            return new LibrarySaveResult(localSaved, serverSaved);
        }

        private async Task<Library?> LoadLocalAsync()
        {
            try
            {
                var json = await _localStorage.GetItemAsStringAsync(StorageKey);
                if (string.IsNullOrWhiteSpace(json))
                    return null;

                var envelope = System.Text.Json.JsonSerializer.Deserialize<Envelope>(
                    json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (envelope?.Library == null || envelope.SchemaVersion > CurrentSchemaVersion)
                {
                    _logger.LogWarning(
                        "Stored local library has unsupported schema version {SchemaVersion}; reseeding from server.",
                        envelope?.SchemaVersion);
                    return null;
                }

                return envelope.Library;
            }
            catch (Exception ex)
            {
                // Corrupt local data must not strand the user: fall
                // through to the server seed.
                _logger.LogWarning(ex, "Could not read local library; reseeding from server.");
                return null;
            }
        }

        private async Task<bool> SaveLocalAsync(Library library)
        {
            try
            {
                var envelope = new Envelope
                {
                    SchemaVersion = CurrentSchemaVersion,
                    SavedAtUtc = DateTimeOffset.UtcNow,
                    Library = library
                };
                // SaveOptions strips Segment.Verses (#27): verses are
                // derived data and never persisted.
                var json = System.Text.Json.JsonSerializer.Serialize(envelope, LibraryJson.SaveOptions);
                await _localStorage.SetItemAsStringAsync(StorageKey, json);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not save library to local storage.");
                return false;
            }
        }

        private async Task<Library?> SeedFromServerAsync(string? libraryCode)
        {
            try
            {
                var code = string.IsNullOrWhiteSpace(libraryCode) ? DefaultLibraryCode : libraryCode;
                var response = await _http.GetStringAsync($"library?key={Uri.EscapeDataString(code)}");
                return JsonConvert.DeserializeObject<Library>(response);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not seed library from server.");
                return null;
            }
        }

        private async Task<bool> SaveServerBackupAsync(Library library)
        {
            try
            {
                // #27: SaveOptions strips Segment.Verses from the
                // payload. In-memory Verses are never nulled — the
                // library is shared with playback.
                var response = await _http.PutAsJsonAsync("library", library, LibraryJson.SaveOptions);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Server backup save failed. Status: {StatusCode}. Local copy is authoritative.",
                        response.StatusCode);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Server backup save failed. Local copy is authoritative.");
                return false;
            }
        }
    }
}

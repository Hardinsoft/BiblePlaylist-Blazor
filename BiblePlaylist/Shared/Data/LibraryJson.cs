using BiblePlaylist.Shared.Playlist;
using System;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace BiblePlaylist.Shared.Data
{
    /// <summary>
    /// Serializer options for saving a <see cref="Library"/> (#27).
    ///
    /// Segment verses are derived data (from VerseStart/VerseEnd plus the
    /// chapter) and are never persisted in library JSON. Newtonsoft strips
    /// them via its [JsonIgnore] on Segment.Verses when the server saves,
    /// but the client PUTs with System.Text.Json (PutAsJsonAsync), which
    /// does not honor that attribute — so every library save uploaded the
    /// full verse arrays for the server to throw away, and stored files
    /// stayed verse-free only as long as the server kept re-serializing
    /// through Newtonsoft.
    ///
    /// These options strip Segment.Verses on the save path only. Do NOT
    /// instead add System.Text.Json's [JsonIgnore] to Segment.Verses:
    /// POST /playlist/inflate returns segments with Verses populated and
    /// ASP.NET serializes that response with System.Text.Json, so an
    /// attribute-level ignore would strip the verses the player needs.
    /// </summary>
    public static class LibraryJson
    {
        public static readonly JsonSerializerOptions SaveOptions = CreateSaveOptions();

        private static JsonSerializerOptions CreateSaveOptions()
        {
            // Match PutAsJsonAsync's default web options, plus the
            // Segment.Verses removal.
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver
                {
                    Modifiers = { RemoveSegmentVerses }
                }
            };
            return options;
        }

        private static void RemoveSegmentVerses(JsonTypeInfo typeInfo)
        {
            if (typeInfo.Type != typeof(Segment))
                return;

            for (int i = typeInfo.Properties.Count - 1; i >= 0; i--)
            {
                if (string.Equals(typeInfo.Properties[i].Name, "verses", StringComparison.OrdinalIgnoreCase))
                    typeInfo.Properties.RemoveAt(i);
            }
        }
    }
}

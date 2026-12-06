using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    /// <summary>The language-selected community snippet supplied by cursorless-talon.</summary>
    public sealed class SnippetInsertionRequest
    {
        public SnippetInsertionRequest(string body, IReadOnlyDictionary<string, string> substitutions, Range insertionRange, string languageId)
        {
            Body = body ?? throw new ArgumentNullException(nameof(body));
            Substitutions = substitutions ?? throw new ArgumentNullException(nameof(substitutions));
            InsertionRange = insertionRange;
            LanguageId = languageId ?? throw new ArgumentNullException(nameof(languageId));
        }

        public string Body { get; }
        public IReadOnlyDictionary<string, string> Substitutions { get; }
        public Range InsertionRange { get; }
        public string LanguageId { get; }
    }

    /// <summary>Matches Cursorless getPreferredSnippet for the custom/list payloads sent by Talon.</summary>
    internal static class CursorlessSnippetResolver
    {
        public static SnippetInsertionRequest Resolve(JObject description, string languageId, Range insertionRange)
        {
            if (description == null) throw new ArgumentNullException(nameof(description));
            if (languageId == null) throw new ArgumentNullException(nameof(languageId));

            var type = (string?)description["type"];
            JObject selected;
            switch (type)
            {
                case "custom":
                    selected = description;
                    break;
                case "list":
                    selected = SelectLanguageSnippet(description, languageId);
                    break;
                case "named":
                    throw new NotSupportedException("Named Cursorless snippets are deprecated; use community .snippet definitions.");
                default:
                    throw new FormatException("The snippetDescription has an unsupported type.");
            }

            var body = selected["body"]?.Type == JTokenType.String
                ? (string?)selected["body"]
                : throw new FormatException("The selected community snippet has no body.");

            var substitutions = selected["substitutions"] as JObject ?? description["substitutions"] as JObject;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (substitutions != null)
            {
                foreach (var property in substitutions.Properties())
                {
                    if (property.Value.Type != JTokenType.String)
                        throw new FormatException($"The snippet substitution '{property.Name}' must be text.");
                    values[property.Name] = property.Value.Value<string>() ?? string.Empty;
                }
            }

            return new SnippetInsertionRequest(body!, values, insertionRange, languageId);
        }

        private static JObject SelectLanguageSnippet(JObject description, string languageId)
        {
            var snippets = (description["snippets"] as JArray)?.OfType<JObject>().ToList()
                ?? throw new FormatException("The snippet list is missing.");
            var fallbackLanguage = (string?)description["fallbackLanguage"];

            var selected = FindBest(snippets.Where(snippet => Languages(snippet).Contains(languageId)).ToList());
            if (selected == null && !string.IsNullOrEmpty(fallbackLanguage))
                selected = FindBest(snippets.Where(snippet => Languages(snippet).Contains(fallbackLanguage!)).ToList());
            if (selected == null)
                selected = snippets.FirstOrDefault(snippet => snippet["languages"] == null);

            if (selected != null) return selected;

            var available = snippets.SelectMany(Languages).Distinct(StringComparer.Ordinal).OrderBy(value => value);
            throw new NotSupportedException(
                $"No community snippet is available for language '{languageId}'. Available languages: {string.Join(", ", available)}.");
        }

        private static JObject? FindBest(IReadOnlyList<JObject> snippets)
        {
            if (snippets.Count == 0) return null;
            return snippets.OrderBy(snippet => Languages(snippet).Count).First();
        }

        private static IReadOnlyList<string> Languages(JObject snippet)
        {
            var languages = snippet["languages"] as JArray;
            if (languages == null) return Array.Empty<string>();

            return languages.Values<string>()
                .Where(value => !string.IsNullOrEmpty(value))
                .Select(value => value!)
                .ToArray();
        }
    }
}

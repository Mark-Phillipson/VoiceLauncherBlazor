using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/core/inferFullTargetDescriptor.ts, handleHoistedModifiers.ts, and
    // processTargets/TargetPipelineRunner.ts.

    /// <summary>
    /// Fills in what the spoken form left out: a target without a mark means the selection, and one
    /// without modifiers reuses the previous target's, so "take line air and bat" means
    /// "take line air and line bat".
    /// </summary>
    internal static class Inference
    {
        public static JObject Infer(JObject target, List<JObject> previous)
        {
            switch (Json.Text(target["type"]))
            {
                case "list":
                {
                    var elements = target["elements"] as JArray ?? throw new FormatException("The list target has no elements.");
                    if (elements.Count == 0) throw new CursorlessCommandException("Error", "The list target has no elements.");
                    var partials = elements.OfType<JObject>().ToList();
                    if (partials.Count != elements.Count) throw new FormatException("A list element is not a target.");
                    var inferred = partials.Select((element, index) =>
                    {
                        var elementPrevious = previous.Concat(partials.Take(index)).ToList();
                        switch (Json.Text(element["type"]))
                        {
                            case "range": return InferRange(element, elementPrevious);
                            case "primitive": return InferPrimitive(element, elementPrevious);
                            default: throw new NotSupportedException($"'{Json.Text(element["type"]) ?? "?"}' list elements are not supported.");
                        }
                    }).ToList();
                    return new JObject { ["type"] = "list", ["elements"] = new JArray(inferred) };
                }
                case "range": return InferRange(target, previous);
                case "primitive": return InferPrimitive(target, previous);
                case "implicit": return target;
                default: throw new NotSupportedException($"'{Json.Text(target["type"]) ?? "?"}' targets are not supported.");
            }
        }

        private static JObject InferRange(JObject target, List<JObject> previous)
        {
            foreach (var property in target.Properties())
            {
                switch (property.Name)
                {
                    case "type": case "anchor": case "active": case "excludeAnchor": case "excludeActive": case "rangeType": break;
                    default: throw new NotSupportedException($"The range option '{property.Name}' is not supported yet.");
                }
            }
            var anchor = target["anchor"] as JObject ?? throw new FormatException("The range target has no anchor.");
            var active = target["active"] as JObject ?? throw new FormatException("The range target has no active end.");
            var rangeType = Json.Text(target["rangeType"]) ?? "continuous";
            var fullAnchor = Json.Text(anchor["type"]) == "implicit" ? anchor : InferPrimitive(anchor, previous);
            var fullActive = InferPrimitive(active, previous.Concat(new[] { anchor }).ToList());
            // "every line air past bat" hoists the "every" over the whole range.
            if (rangeType == "continuous" && fullAnchor["modifiers"] is JArray anchorModifiers
                && anchorModifiers.OfType<JObject>().Any(IsHoisted))
                throw new NotSupportedException("'every' or 'instance' over a range is not supported in Visual Studio yet.");
            return new JObject
            {
                ["type"] = "range",
                ["rangeType"] = rangeType,
                ["excludeAnchor"] = Json.Flag(target["excludeAnchor"]),
                ["excludeActive"] = Json.Flag(target["excludeActive"]),
                ["anchor"] = fullAnchor,
                ["active"] = fullActive,
            };
        }

        private static bool IsHoisted(JObject modifier)
        {
            var type = Json.Text(modifier["type"]);
            var scope = Json.Text(modifier["scopeType"]?["type"]);
            return (type == "everyScope" && scope != "instance")
                || ((type == "everyScope" || type == "relativeScope" || type == "ordinalScope") && scope == "instance");
        }

        private static JObject InferPrimitive(JObject target, List<JObject> previous)
        {
            foreach (var property in target.Properties())
            {
                if (property.Name != "type" && property.Name != "mark" && property.Name != "modifiers")
                    throw new NotSupportedException($"The target option '{property.Name}' is not supported.");
            }
            var modifiers = target["modifiers"] as JArray;
            var inferPreviousMark = modifiers != null && modifiers.Any(modifier => Json.Text(modifier["type"]) == "inferPreviousMark");
            var mark = target["mark"] as JObject
                ?? (inferPreviousMark ? Previous(previous, primitive => primitive["mark"] as JObject) : null)
                ?? new JObject { ["type"] = "cursor" };
            var full = Preserved(target) ?? Previous(previous, Preserved) ?? Previous(previous, LineNumberModifiers) ?? new JArray();
            return new JObject { ["type"] = "primitive", ["mark"] = mark.DeepClone(), ["modifiers"] = full };
        }

        private static JArray? Preserved(JObject target)
        {
            var kept = (target["modifiers"] as JArray ?? new JArray())
                .Where(modifier => Json.Text(modifier["type"]) != "inferPreviousMark").ToList();
            return kept.Count > 0 ? new JArray(kept.Select(modifier => modifier.DeepClone())) : null;
        }

        private static JArray? LineNumberModifiers(JObject target)
        {
            var mark = target["mark"];
            var isLineNumber = Json.Text(mark?["type"]) == "lineNumber"
                || (Json.Text(mark?["type"]) == "range"
                    && Json.Text(mark?["anchor"]?["type"]) == "lineNumber" && Json.Text(mark?["active"]?["type"]) == "lineNumber");
            return isLineNumber
                ? new JArray(new JObject { ["type"] = "containingScope", ["scopeType"] = new JObject { ["type"] = "line" } })
                : null;
        }

        /// <summary>Walks back through earlier targets (and their anchors and elements) for the first value.</summary>
        private static T? Previous<T>(IEnumerable<JObject> previous, Func<JObject, T?> get) where T : class
        {
            foreach (var target in previous.Reverse())
            {
                T? value = null;
                switch (Json.Text(target["type"]))
                {
                    case "primitive": value = get(target); break;
                    case "range": value = target["anchor"] is JObject anchor ? Previous(new[] { anchor }, get) : null; break;
                    case "list": value = Previous((target["elements"] as JArray ?? new JArray()).OfType<JObject>(), get); break;
                }
                if (value != null) return value;
            }
            return null;
        }
    }

    /// <summary>Turns full target descriptions into targets: a mark, then its modifiers in spoken order.</summary>
    internal sealed class TargetPipeline
    {
        private readonly EditorState state;
        private readonly IHatLookup hats;

        public TargetPipeline(EditorState state, IHatLookup hats)
        {
            this.state = state;
            this.hats = hats;
        }

        public IReadOnlyList<Target> Process(JObject target) => Process(target, expandUntypedEmpty: true);

        public IReadOnlyList<Target> ProcessOriginal(JObject target) => Process(target, expandUntypedEmpty: false);

        private IReadOnlyList<Target> Process(JObject target, bool expandUntypedEmpty)
        {
            switch (Json.Text(target["type"]))
            {
                case "list": return ((JArray)target["elements"]!).OfType<JObject>().SelectMany(item => Process(item, expandUntypedEmpty)).ToList();
                case "range": return ProcessRange(target, expandUntypedEmpty);
                case "primitive": return ProcessPrimitive(target, expandUntypedEmpty);
                // The selections, as in the destination of "bring air". No modifiers apply.
                case "implicit": return state.Selections.Select(selection => Target.Implicit(selection.Range, selection.IsReversed)).ToList();
                default: throw new NotSupportedException($"'{Json.Text(target["type"]) ?? "?"}' targets are not supported in Visual Studio yet.");
            }
        }

        private IReadOnlyList<Target> ProcessRange(JObject target, bool expandUntypedEmpty)
        {
            if (Json.Text(target["rangeType"]) != "continuous")
                throw new NotSupportedException($"'{Json.Text(target["rangeType"])}' ranges are not supported in Visual Studio yet.");
            var anchor = (JObject)target["anchor"]!;
            if (Json.Text(anchor["type"]) != "primitive")
                throw new NotSupportedException("Ranges starting from the current selection without a mark are not supported yet.");
            var anchors = ProcessPrimitive(anchor, expandUntypedEmpty);
            var actives = ProcessPrimitive((JObject)target["active"]!, expandUntypedEmpty);
            if (anchors.Count != actives.Count)
                throw new CursorlessCommandException("Error", "AnchorTargets and activeTargets lengths don't match");
            var excludeAnchor = (bool)target["excludeAnchor"]!;
            var excludeActive = (bool)target["excludeActive"]!;
            return anchors.Select((start, index) =>
                Ranges.FromAnchorToActive(state.Document, start, actives[index], excludeAnchor, excludeActive)).ToList();
        }

        private IReadOnlyList<Target> ProcessPrimitive(JObject target, bool expandUntypedEmpty)
        {
            // Modifiers arrive in reverse spoken order. Stages are built before the mark is resolved,
            // so an unsupported modifier is reported even when the mark is missing.
            var stages = ((JArray)target["modifiers"]!).OfType<JObject>().Reverse()
                .Select(modifier => Modifiers.Create(modifier, state.Document, state.LanguageId, state.Captures)).ToList();
            if (expandUntypedEmpty) stages.Add(Modifiers.ContainingTokenIfUntypedEmpty(state.Document, state.LanguageId));
            IReadOnlyList<Target> targets = Mark((JObject)target["mark"]!);
            var multiple = targets.Count > 1;
            foreach (var stage in stages)
                targets = targets.SelectMany(current => stage(current, multiple)).ToList();
            return targets;
        }

        private IReadOnlyList<Target> Mark(JObject mark)
        {
            var markType = Json.Text(mark["type"]);
            switch (markType)
            {
                case "decoratedSymbol":
                {
                    var style = Json.Text(mark["symbolColor"]);
                    var character = Json.Text(mark["character"]);
                    if (style == null || character == null) throw new FormatException("The hat mark has no character or style.");
                    if (!hats.TryGetToken(style, character, out var token))
                        throw new CursorlessCommandException("Error", $"Couldn't find mark {style} '{character}'");
                    return new[] { Target.Untyped(token, isReversed: false, hasExplicitRange: false) };
                }
                case "cursor":
                    // "this": each selection, as typed by the user.
                    return state.Selections.Select(selection => Target.Untyped(selection.Range, selection.IsReversed,
                        hasExplicitRange: !selection.IsEmpty, TextualType.Character)).ToList();
                default:
                    throw new NotSupportedException($"'{markType ?? "?"}' marks are not supported in Visual Studio yet.");
            }
        }
    }

    internal static class Json
    {
        public static string? Text(JToken? token) => token?.Type == JTokenType.String ? (string?)token : null;
        public static bool Flag(JToken? token) => token?.Type == JTokenType.Boolean && (bool)token;
    }
}

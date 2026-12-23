using System;
using System.Text;

namespace Zhongyi
{
    /// <summary>
    /// Splits a model response of the form
    /// &lt;translation&gt;...&lt;/translation&gt;&lt;explanation&gt;...&lt;/explanation&gt;
    /// into translation and explanation parts while streaming.
    /// </summary>
    internal sealed class SectionStreamParser
    {
        private const string TranslationOpen = "<translation>";
        private const string TranslationClose = "</translation>";
        private const string ExplanationOpen = "<explanation>";
        private const string ExplanationClose = "</explanation>";

        private readonly StringBuilder _raw = new StringBuilder();
        private readonly Action<string> _onTranslation;
        private readonly Action<string> _onExplanation;
        private bool _translationOpenSeen;
        private bool _explanationOpenSeen;
        private int _translationStart = -1;
        private int _translationEnd = -1;
        private int _translationEmit = -1;
        private int _explanationStart = -1;
        private int _explanationEnd = -1;
        private int _explanationEmit = -1;

        public string Translation { get; private set; }
        public string Explanation { get; private set; }

        public SectionStreamParser(Action<string> onTranslation, Action<string> onExplanation)
        {
            _onTranslation = onTranslation;
            _onExplanation = onExplanation;
            Translation = string.Empty;
            Explanation = string.Empty;
        }

        public void Feed(string chunk)
        {
            if (!string.IsNullOrEmpty(chunk)) _raw.Append(chunk);
            Emit(false);
        }

        public void Complete()
        {
            Emit(true);
            ExtractFinal();
        }

        private void Emit(bool final)
        {
            string raw = _raw.ToString();

            if (!_translationOpenSeen)
            {
                int open = IndexOfIgnoreCase(raw, TranslationOpen, 0);
                if (open >= 0)
                {
                    _translationOpenSeen = true;
                    _translationStart = open + TranslationOpen.Length;
                }
            }
            if (_translationOpenSeen)
            {
                if (_translationEnd < 0)
                {
                    int close = IndexOfIgnoreCase(raw, TranslationClose, _translationStart);
                    if (close >= 0)
                    {
                        _translationEnd = close;
                    }
                    else
                    {
                        int explanationOpen = IndexOfIgnoreCase(raw, ExplanationOpen, _translationStart);
                        if (explanationOpen >= 0) _translationEnd = explanationOpen;
                    }
                }

                int emitEnd;
                if (_translationEnd >= 0) emitEnd = _translationEnd;
                else if (final) emitEnd = raw.Length;
                else emitEnd = raw.Length - PartialTagSuffix(raw, TranslationClose, ExplanationOpen);

                EmitSection(raw, _translationStart, emitEnd, ref _translationEmit, _onTranslation);
            }

            if (!_explanationOpenSeen)
            {
                int searchFrom = _translationOpenSeen ? _translationStart : 0;
                int open = IndexOfIgnoreCase(raw, ExplanationOpen, searchFrom);
                if (open >= 0)
                {
                    _explanationOpenSeen = true;
                    _explanationStart = open + ExplanationOpen.Length;
                }
            }
            if (_explanationOpenSeen)
            {
                if (_explanationEnd < 0)
                {
                    int close = IndexOfIgnoreCase(raw, ExplanationClose, _explanationStart);
                    if (close >= 0) _explanationEnd = close;
                }

                int emitEnd;
                if (_explanationEnd >= 0) emitEnd = _explanationEnd;
                else if (final) emitEnd = raw.Length;
                else emitEnd = raw.Length - PartialTagSuffix(raw, ExplanationClose, null);

                EmitSection(raw, _explanationStart, emitEnd, ref _explanationEmit, _onExplanation);
            }
        }

        private static void EmitSection(string raw, int start, int end, ref int emitPosition, Action<string> callback)
        {
            if (end <= start) return;
            if (emitPosition < 0)
            {
                int first = start;
                while (first < end && char.IsWhiteSpace(raw[first])) first++;
                if (first >= end) return;
                emitPosition = first;
            }
            if (emitPosition >= end) return;
            string delta = raw.Substring(emitPosition, end - emitPosition);
            emitPosition = end;
            if (callback != null) callback(delta);
        }

        private void ExtractFinal()
        {
            string raw = _raw.ToString();
            int translationOpen = IndexOfIgnoreCase(raw, TranslationOpen, 0);
            int explanationOpen = IndexOfIgnoreCase(raw, ExplanationOpen, 0);
            int translationClose = -1;
            int explanationClose = -1;
            if (translationOpen >= 0)
            {
                translationClose = IndexOfIgnoreCase(raw, TranslationClose, translationOpen + TranslationOpen.Length);
            }
            if (explanationOpen >= 0)
            {
                explanationClose = IndexOfIgnoreCase(raw, ExplanationClose, explanationOpen + ExplanationOpen.Length);
            }

            string translation;
            if (translationOpen >= 0)
            {
                int start = translationOpen + TranslationOpen.Length;
                int end;
                if (translationClose >= 0) end = translationClose;
                else if (explanationOpen > start) end = explanationOpen;
                else end = raw.Length;
                translation = raw.Substring(start, Math.Max(0, end - start));
            }
            else if (explanationOpen >= 0)
            {
                translation = raw.Substring(0, explanationOpen);
            }
            else
            {
                translation = raw;
            }

            string explanation;
            if (explanationOpen >= 0)
            {
                int start = explanationOpen + ExplanationOpen.Length;
                int end = explanationClose >= 0 ? explanationClose : raw.Length;
                explanation = raw.Substring(start, Math.Max(0, end - start));
            }
            else if (translationClose >= 0)
            {
                explanation = raw.Substring(translationClose + TranslationClose.Length);
            }
            else
            {
                explanation = string.Empty;
            }

            Translation = translationOpen >= 0 ? translation.Trim() : CleanFallback(translation);
            Explanation = explanationOpen >= 0 ? explanation.Trim() : CleanFallback(explanation);
            if (Translation.Length == 0 && Explanation.Length == 0 && raw.Trim().Length > 0)
            {
                Translation = CleanFallback(raw);
            }
        }

        private static string CleanFallback(string value)
        {
            string text = (value ?? string.Empty).Trim();
            if (text.Length == 0) return text;
            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                int lineEnd = text.IndexOf('\n');
                if (lineEnd >= 0) text = text.Substring(lineEnd + 1).TrimStart();
            }
            if (text.EndsWith("```", StringComparison.Ordinal))
            {
                text = text.Substring(0, text.Length - 3).TrimEnd();
            }
            return text.Trim();
        }

        private static int PartialTagSuffix(string text, string firstTag, string secondTag)
        {
            int result = 0;
            if (!string.IsNullOrEmpty(firstTag)) result = Math.Max(result, PartialSuffix(text, firstTag));
            if (!string.IsNullOrEmpty(secondTag)) result = Math.Max(result, PartialSuffix(text, secondTag));
            return result;
        }

        private static int PartialSuffix(string text, string tag)
        {
            int max = Math.Min(tag.Length - 1, text.Length);
            for (int length = max; length >= 1; length--)
            {
                if (text.EndsWith(tag.Substring(0, length), StringComparison.OrdinalIgnoreCase))
                {
                    return length;
                }
            }
            return 0;
        }

        private static int IndexOfIgnoreCase(string text, string value, int startIndex)
        {
            if (startIndex < 0) startIndex = 0;
            if (startIndex > text.Length) return -1;
            return text.IndexOf(value, startIndex, StringComparison.OrdinalIgnoreCase);
        }
    }
}

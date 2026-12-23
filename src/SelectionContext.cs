using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;

namespace Zhongyi
{
    /// <summary>A small window of text around the current selection. Truncated with ellipses.</summary>
    internal sealed class SelectionContext
    {
        public string Before = string.Empty;
        public string After = string.Empty;

        public bool HasAny
        {
            get { return Before.Length > 0 || After.Length > 0; }
        }

        public static SelectionContext Create(string before, string after, int maxCharsPerSide)
        {
            string cleanBefore = Clean(before, true, maxCharsPerSide);
            string cleanAfter = Clean(after, false, maxCharsPerSide);
            if (cleanBefore.Length == 0 && cleanAfter.Length == 0) return null;
            SelectionContext context = new SelectionContext();
            context.Before = cleanBefore;
            context.After = cleanAfter;
            return context;
        }

        private static string Clean(string raw, bool keepEnd, int maxChars)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string text = raw.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ');
            StringBuilder sb = new StringBuilder();
            bool lastWasSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n')
                {
                    while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
                    if (sb.Length == 0) continue;
                    if (sb[sb.Length - 1] == '\n') continue;
                    sb.Append('\n');
                    lastWasSpace = false;
                }
                else if (char.IsWhiteSpace(c))
                {
                    if (sb.Length == 0 || lastWasSpace) continue;
                    sb.Append(' ');
                    lastWasSpace = true;
                }
                else
                {
                    sb.Append(c);
                    lastWasSpace = false;
                }
            }
            string clean = sb.ToString().Trim();
            if (clean.Length == 0) return string.Empty;
            bool truncated = clean.Length > maxChars;
            if (truncated)
            {
                clean = keepEnd ? clean.Substring(clean.Length - maxChars) : clean.Substring(0, maxChars);
                clean = clean.Trim();
                if (clean.Length == 0) return string.Empty;
                clean = keepEnd ? "…" + clean : clean + "…";
            }
            return clean;
        }
    }

    internal sealed class UiaSelectionResult
    {
        public bool Completed;
        public bool SelectionMatched;
        public bool TextControlFocused;
        public SelectionContext Context;
    }

    internal static class SelectionContextProvider
    {
        public const int MaxSelectionCharsForContext = 160;
        public const int MaxContextCharsPerSide = 240;
        public const int KeyboardWordSteps = 28;
        public const int UiaTimeoutMs = 1500;

        public static bool IsShortSelection(string rawText)
        {
            if (string.IsNullOrEmpty(rawText)) return false;
            return rawText.Trim().Length > 0 && rawText.Trim().Length <= MaxSelectionCharsForContext;
        }

        public static bool IsKeyboardEligible(string rawText)
        {
            if (!IsShortSelection(rawText)) return false;
            if (rawText.Length > MaxSelectionCharsForContext + 16) return false;
            for (int i = 0; i < rawText.Length; i++)
            {
                char c = rawText[i];
                if (c == '\r' || c == '\n') return false;
                if (char.IsSurrogate(c)) return false;
            }
            return true;
        }

        /// <summary>Runs on a background STA thread. Walks from the focused element up to a TextPattern.</summary>
        public static UiaSelectionResult TryUia(string selectedText)
        {
            UiaSelectionResult result = new UiaSelectionResult();
            try
            {
                Diag.Info("UIA worker: begin");
                AutomationElement element = AutomationElement.FocusedElement;
                Diag.Info("UIA worker: focus acquired");
                int depth = 0;
                while (element != null && depth < 9)
                {
                    bool isPassword = false;
                    try { isPassword = element.Current.IsPassword; } catch { }
                    if (isPassword)
                    {
                        Diag.Info("UIA worker: password control, skipped");
                        return result;
                    }
                    ControlType controlType = null;
                    try { controlType = element.Current.ControlType; } catch { }
                    if (IsTextControlType(controlType)) result.TextControlFocused = true;

                    object patternObject = null;
                    bool hasPattern = false;
                    try { hasPattern = element.TryGetCurrentPattern(TextPattern.Pattern, out patternObject); } catch { }
                    if (hasPattern)
                    {
                        TextPattern pattern = patternObject as TextPattern;
                        if (pattern != null)
                        {
                            result.TextControlFocused = true;
                            Diag.Info("UIA worker: text pattern found at depth=" + depth.ToString());
                            TextPatternRange matched = FindMatchingSelection(pattern, selectedText);
                            if (matched != null)
                            {
                                result.SelectionMatched = true;
                                Diag.Info("UIA worker: selection matched, extracting context");
                                string before = string.Empty;
                                string after = string.Empty;
                                try { before = ExtractBefore(matched, MaxContextCharsPerSide); } catch { }
                                try { after = ExtractAfter(matched, MaxContextCharsPerSide); } catch { }
                                result.Context = SelectionContext.Create(before, after, MaxContextCharsPerSide);
                                result.Completed = true;
                                Diag.Info("UIA worker: completed with selection match, before=" + before.Length.ToString() +
                                          ", after=" + after.Length.ToString());
                                return result;
                            }
                        }
                    }

                    try { element = TreeWalker.ControlViewWalker.GetParent(element); }
                    catch { element = null; }
                    depth++;
                }
                result.Completed = true;
                Diag.Info("UIA worker: completed without a selection match");
                return result;
            }
            catch (Exception ex)
            {
                Diag.WarnException("UIA context capture error", ex);
                result.Completed = false;
                return result;
            }
        }

        private static bool IsTextControlType(ControlType type)
        {
            if (type == null) return false;
            return type == ControlType.Edit || type == ControlType.Document;
        }

        private static TextPatternRange FindMatchingSelection(TextPattern pattern, string selectedText)
        {
            try
            {
                TextPatternRange[] selections = pattern.GetSelection();
                if (selections == null) return null;
                for (int i = 0; i < selections.Length; i++)
                {
                    string rangeText = null;
                    try { rangeText = selections[i].GetText(-1); } catch { }
                    if (SelectionMatches(selectedText, rangeText)) return selections[i];
                }
            }
            catch
            {
            }
            return null;
        }

        private static string ExtractBefore(TextPatternRange selection, int maxChars)
        {
            TextPatternRange range = selection.Clone();
            range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -maxChars);
            return range.GetText(-1);
        }

        private static string ExtractAfter(TextPatternRange selection, int maxChars)
        {
            TextPatternRange range = selection.Clone();
            range.MoveEndpointByRange(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End);
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, maxChars);
            return range.GetText(-1);
        }

        private static bool SelectionMatches(string expected, string actual)
        {
            string a = NormalizeForCompare(expected);
            string b = NormalizeForCompare(actual);
            if (a.Length == 0 || b.Length == 0) return false;
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            // Some providers add line-break or zero-width padding around the copied selection.
            if (a.Length > b.Length && a.Length - b.Length <= 8 && a.IndexOf(b, StringComparison.Ordinal) >= 0) return true;
            if (b.Length > a.Length && b.Length - a.Length <= 8 && b.IndexOf(a, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static string NormalizeForCompare(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            StringBuilder sb = new StringBuilder();
            bool lastSpace = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\u200B' || c == '\uFEFF' || c == '\u200E' || c == '\u200F') continue;
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0 && !lastSpace)
                    {
                        sb.Append(' ');
                        lastSpace = true;
                    }
                }
                else
                {
                    sb.Append(c);
                    lastSpace = false;
                }
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// Only used for apps without a UIA text provider (for example WPS Writer). Briefly selects
        /// a few words before and after the current selection, copies them, and restores the original
        /// selection and clipboard. All calls happen on the UI thread.
        /// </summary>
        public static async Task<SelectionContext> CaptureKeyboardAsync(string selectedText, IntPtr expectedForeground)
        {
            if (!IsKeyboardEligible(selectedText)) return null;
            if (Native.GetForegroundWindow() != expectedForeground) return null;
            if (!await ClipboardHelper.WaitForModifiersReleasedAsync(1100)) return null;
            if (Native.GetForegroundWindow() != expectedForeground) return null;

            IDataObject backup = ClipboardHelper.CloneClipboardData();
            int stage = 0; // 1: left context selected, 2: original selection restored, 3: right context selected
            bool leftHadSelection = false;
            try
            {
                if (!Native.SendKeyChord(false, false, false, (ushort)Keys.Left, 1)) return null;
                await Task.Delay(25);
                if (Native.GetForegroundWindow() != expectedForeground) return null;

                if (!Native.SendKeyChord(true, true, false, (ushort)Keys.Left, KeyboardWordSteps)) return null;
                await Task.Delay(45);
                string leftText = await ClipboardHelper.CopySelectedTextAsync(1200);
                if (!string.IsNullOrEmpty(leftText))
                {
                    leftHadSelection = true;
                    stage = 1;
                    if (!Native.SendKeyChord(false, false, false, (ushort)Keys.Right, 1)) return null;
                    await Task.Delay(25);
                }

                if (Native.GetForegroundWindow() != expectedForeground) return null;
                if (!Native.SendKeyChord(false, true, false, (ushort)Keys.Right, selectedText.Length)) return null;
                await Task.Delay(35);
                stage = 2;

                string check = await ClipboardHelper.CopySelectedTextAsync(1200);
                if (!string.Equals(check, selectedText, StringComparison.Ordinal)) return null;

                if (!Native.SendKeyChord(true, true, false, (ushort)Keys.Right, KeyboardWordSteps)) return null;
                await Task.Delay(45);
                stage = 3;
                string rightSelection = await ClipboardHelper.CopySelectedTextAsync(1200);

                if (!Native.SendKeyChord(false, false, false, (ushort)Keys.Left, 1)) return null;
                await Task.Delay(25);
                if (!Native.SendKeyChord(false, true, false, (ushort)Keys.Right, selectedText.Length)) return null;
                await Task.Delay(25);
                stage = 2;

                string afterText = string.Empty;
                if (!string.IsNullOrEmpty(rightSelection) && rightSelection.StartsWith(selectedText, StringComparison.Ordinal))
                {
                    afterText = rightSelection.Substring(selectedText.Length);
                }
                return SelectionContext.Create(leftHadSelection ? leftText : string.Empty, afterText, MaxContextCharsPerSide);
            }
            catch (Exception ex)
            {
                Diag.WarnException("Keyboard context capture error", ex);
                return null;
            }
            finally
            {
                try
                {
                    if (Native.GetForegroundWindow() == expectedForeground)
                    {
                        if (stage == 1)
                        {
                            Native.SendKeyChord(false, false, false, (ushort)Keys.Right, 1);
                            Native.SendKeyChord(false, true, false, (ushort)Keys.Right, selectedText.Length);
                        }
                        else if (stage == 3)
                        {
                            Native.SendKeyChord(false, false, false, (ushort)Keys.Left, 1);
                            Native.SendKeyChord(false, true, false, (ushort)Keys.Right, selectedText.Length);
                        }
                    }
                }
                catch
                {
                }
                if (backup != null) ClipboardHelper.SetDataObject(backup);
            }
        }
    }
}

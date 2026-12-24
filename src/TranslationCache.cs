using System;
using System.Collections.Generic;

namespace Zhongyi
{
    /// <summary>Immutable copy of one temporary record for restoring the last translation in the popup.</summary>
    internal sealed class TranslationRecord
    {
        public readonly TranslationCacheKey Key;
        public readonly string OriginalText;
        public readonly TranslationResult Result;

        public TranslationRecord(TranslationCacheKey key, string originalText, TranslationResult result)
        {
            Key = key;
            OriginalText = originalText ?? string.Empty;
            Result = result;
        }
    }

    /// <summary>
    /// Identifies a translation request. Context and output-affecting settings are part of the key,
    /// so the same word in a different sentence (or with a different target/model) is not reused.
    /// The source text is kept in memory only and is never written to disk or logged by this type.
    /// </summary>
    internal sealed class TranslationCacheKey : IEquatable<TranslationCacheKey>
    {
        public readonly string Source;
        public readonly string Target;
        public readonly string Model;
        public readonly string BaseUrl;
        public readonly string ContextBefore;
        public readonly string ContextAfter;
        public readonly bool Explain;

        public TranslationCacheKey(string source, string target, string model, string baseUrl,
            string contextBefore, string contextAfter, bool explain)
        {
            Source = source ?? string.Empty;
            Target = target ?? string.Empty;
            Model = string.IsNullOrWhiteSpace(model) ? "deepseek-flash" : model.Trim();
            BaseUrl = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
            ContextBefore = contextBefore ?? string.Empty;
            ContextAfter = contextAfter ?? string.Empty;
            Explain = explain;
        }

        public bool Equals(TranslationCacheKey other)
        {
            if (ReferenceEquals(other, null)) return false;
            if (ReferenceEquals(this, other)) return true;
            return Explain == other.Explain &&
                   string.Equals(Source, other.Source, StringComparison.Ordinal) &&
                   string.Equals(Target, other.Target, StringComparison.Ordinal) &&
                   string.Equals(Model, other.Model, StringComparison.Ordinal) &&
                   string.Equals(BaseUrl, other.BaseUrl, StringComparison.Ordinal) &&
                   string.Equals(ContextBefore, other.ContextBefore, StringComparison.Ordinal) &&
                   string.Equals(ContextAfter, other.ContextAfter, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as TranslationCacheKey);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + (Explain ? 1 : 0);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Source);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Target);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Model);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(BaseUrl);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(ContextBefore);
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(ContextAfter);
                return hash;
            }
        }
    }

    /// <summary>
    /// Small in-memory LRU of successful translations for the current Zhongyi process.
    /// A cache hit is displayed immediately without another API request; an explicit retry
    /// ("翻译" / Ctrl+Enter) still bypasses it so the user can always request a fresh result.
    /// </summary>
    internal sealed class TranslationCache
    {
        public const int DefaultCapacity = 24;

        private sealed class Entry
        {
            public TranslationCacheKey Key;
            public string OriginalText;
            public TranslationResult Result;
        }

        private readonly int _capacity;
        private readonly object _sync = new object();
        private readonly Dictionary<TranslationCacheKey, LinkedListNode<Entry>> _lookup =
            new Dictionary<TranslationCacheKey, LinkedListNode<Entry>>();
        private readonly LinkedList<Entry> _lru = new LinkedList<Entry>();

        public TranslationCache() : this(DefaultCapacity) { }

        public TranslationCache(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            _capacity = capacity;
        }

        public int Capacity { get { return _capacity; } }

        public int Count
        {
            get { lock (_sync) { return _lru.Count; } }
        }

        public bool TryGet(TranslationCacheKey key, out TranslationResult result)
        {
            return TryGet(key, null, out result);
        }

        /// <summary>
        /// Looks up a cached result. If originalText is supplied, it becomes the text restored by
        /// the "last translation" action (it can differ from the key when input exceeded 4,000 chars).
        /// </summary>
        public bool TryGet(TranslationCacheKey key, string originalText, out TranslationResult result)
        {
            result = null;
            if (key == null) return false;
            lock (_sync)
            {
                LinkedListNode<Entry> node;
                if (!_lookup.TryGetValue(key, out node)) return false;
                _lru.Remove(node);
                _lru.AddFirst(node);
                if (!string.IsNullOrEmpty(originalText)) node.Value.OriginalText = originalText;
                result = Clone(node.Value.Result);
                return true;
            }
        }

        public void Store(TranslationCacheKey key, TranslationResult result)
        {
            Store(key, result, null);
        }

        public void Store(TranslationCacheKey key, TranslationResult result, string originalText)
        {
            if (key == null || result == null) return;
            string translated = result.Text ?? string.Empty;
            if (translated.Length == 0) return;
            string original = string.IsNullOrEmpty(originalText) ? key.Source : originalText;

            lock (_sync)
            {
                LinkedListNode<Entry> existing;
                if (_lookup.TryGetValue(key, out existing))
                {
                    existing.Value.OriginalText = original;
                    existing.Value.Result = Clone(result);
                    _lru.Remove(existing);
                    _lru.AddFirst(existing);
                    return;
                }

                Entry entry = new Entry();
                entry.Key = key;
                entry.OriginalText = original;
                entry.Result = Clone(result);
                LinkedListNode<Entry> node = _lru.AddFirst(entry);
                _lookup.Add(key, node);
                while (_lru.Count > _capacity)
                {
                    LinkedListNode<Entry> oldest = _lru.Last;
                    _lru.RemoveLast();
                    _lookup.Remove(oldest.Value.Key);
                }
            }
        }

        /// <summary>
        /// Returns the most recently translated/retrieved record. Closing the popup does not
        /// remove it; only a new successful translation/cache hit reorders it, and process exit clears it.
        /// </summary>
        public bool TryGetMostRecent(out TranslationRecord record)
        {
            record = null;
            lock (_sync)
            {
                LinkedListNode<Entry> newest = _lru.First;
                if (newest == null) return false;
                Entry entry = newest.Value;
                record = new TranslationRecord(entry.Key, entry.OriginalText ?? entry.Key.Source, Clone(entry.Result));
                return true;
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                _lookup.Clear();
                _lru.Clear();
            }
        }

        private static TranslationResult Clone(TranslationResult source)
        {
            TranslationResult copy = new TranslationResult();
            copy.Text = source.Text ?? string.Empty;
            copy.Explanation = source.Explanation ?? string.Empty;
            copy.Truncated = source.Truncated;
            copy.PromptTokens = source.PromptTokens;
            copy.CompletionTokens = source.CompletionTokens;
            copy.TotalTokens = source.TotalTokens;
            copy.Model = source.Model ?? string.Empty;
            copy.FinishReason = source.FinishReason ?? string.Empty;
            return copy;
        }
    }
}

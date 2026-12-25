using System;
using System.Collections.Generic;

namespace Zhongyi
{
    /// <summary>一条临时记录的不可变副本，供托盘「打开上次翻译」恢复使用。</summary>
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
    /// 一次翻译请求的缓存键。上下文和影响输出的设置都参与键计算，
    /// 因此同一个词在不同句子、不同目标语言或模型下不会被错误复用。
    /// 原文只保存在内存中，此类型不写磁盘也不记日志。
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
    /// 仅存在于当前进程内存中的小型 LRU 成功译文缓存。
    /// 命中时直接显示、不再请求 API；但用户点「翻译」或按 Ctrl+Enter 主动重试会绕过缓存，
    /// 以便随时拿到模型的最新结果。
    /// </summary>
    internal sealed class TranslationCache
    {
        public const int DefaultCapacity = 24;

        // 字典负责 O(1) 查找，链表头尾表示最近/最久使用，容量满时淘汰链表尾节点。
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
        /// 查找缓存结果。传入 originalText 时会覆盖「上次翻译」恢复用的完整原文
        /// （输入超过 4,000 字时，缓存键里只有截断后的预览文本，两者会不一致）。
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
        /// 返回最近一次成功翻译或命中的记录。关闭浮窗不会清除它，
        /// 只有新的成功翻译/缓存命中会改变顺序，进程退出后自然清空。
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

        // 存入/取出都做值拷贝，防止调用方改动缓存中的 Result 对象。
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

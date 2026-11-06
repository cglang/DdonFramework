using System;
using System.Collections.Generic;

namespace Ddon.VitrinPLC.Models
{
    // ─────────────────────────────────────────────
    // 扫描完成事件参数
    // ─────────────────────────────────────────────
    public sealed class ScanCompletedEventArgs : EventArgs
    {
        public long Version { get; init; }
        public DateTime CompletedAt { get; init; }
        public TimeSpan Elapsed { get; init; }
        public IReadOnlyList<TagChange> Changes { get; init; } = Array.Empty<TagChange>();

        /// <summary>本次扫描读取失败的区域（如某个 DB 不存在），这些区域本轮未刷新。</summary>
        public IReadOnlyList<string> FailedRegions { get; init; } = Array.Empty<string>();

        public bool HasChanges => Changes.Count > 0;
        public bool HasFailures => FailedRegions.Count > 0;
    }
}

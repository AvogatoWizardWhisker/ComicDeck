using System;
using System.Collections.Generic;
using System.Text;

namespace ComicDeck.Core.Models
{
    /// <summary> Reading progress for a file that is not in the library</summary>
    public class RecentFile
    {
        public int Id { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public long FileSize { get; set; }
        public DateTime FileModifiedUtc { get; set; }
        public int PageCount { get; set; }
        public int CurrentPage { get; set; }
        public ReadStatus Status { get; set; }
        public DateTime LastReadUtc { get; set; }
    }
}

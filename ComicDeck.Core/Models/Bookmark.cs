using System;
using System.Collections.Generic;
using System.Text;

namespace ComicDeck.Core.Models
{
    public class Bookmark
    {
        public int Id { get; set; }

        ///<summary> Library comic id, or 0 for a file outside the library (then FilePath is set) </summary>
        public int ComicId { get; set; }
        public string FilePath { get; set; } = string.Empty;

        ///<summary> 0-based page index </summary>
        public int PageIndex { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedUtc { get; set; }
    }
}

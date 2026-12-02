using System;
using System.Collections.Generic;
using System.Text;

namespace ComicDeck.Core.Models
{
    /// <summary> Per-comic reader ovverrides. A null field means "use the default". </summary>
    public class ReaderPrefs
    {
        public int Id { get; set; }

        /// <summary> Library comic id, or 0 for a file outside the library (then FilePath is set) </summary>
        public int comicId { get; set; }
        public string FilePath { get; set; } = string.Empty;
        
        public FitMode? FitMode { get; set; }
        public bool? DoublePage { get; set; }
        public bool? PairingShifted { get; set; }
        public bool? RightToLeft { get; set; }

        public bool IsEmpty =>
            FitMode is null && DoublePage is null && PairingShifted is null && RightToLeft is null;
    }
}

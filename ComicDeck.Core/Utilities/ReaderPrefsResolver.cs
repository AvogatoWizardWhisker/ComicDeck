using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Utilities
{
    public readonly record struct EffectiveReaderOptions(FitMode Fit, bool DoublePage, bool Shifted, bool RightToLeft);
    
    public static class ReaderPrefsResolver
    {
        ///<summary> Per comic overrides win. Otherwise the global defaults apply, and direction comes from the file's metadata</summary>
        public static EffectiveReaderOptions Resolve(
            ReaderPrefs? prefs, FitMode defaultFit, bool defaultDoublePage, bool metadataRightToLeft) =>
            new(prefs?.FitMode ?? defaultFit,
                prefs?.DoublePage ?? defaultDoublePage,
                prefs?.PairingShifted ?? false,
                prefs?.RightToLeft ?? metadataRightToLeft);
    }
}

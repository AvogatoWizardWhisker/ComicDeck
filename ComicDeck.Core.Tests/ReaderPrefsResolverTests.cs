using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;
using ComicDeck.Core.Utilities;


namespace ComicDeck.Core.Tests
{
    public class ReaderPrefsResolverTests
    {
        [Fact]
        public void Prefs_override_only_the_fields_they_set()
        {
            var prefs = new ReaderPrefs { FitMode = FitMode.OriginalSize, RightToLeft = false };

            var o = ReaderPrefsResolver.Resolve(prefs, FitMode.FitPage, true, metadataRightToLeft: true);

            Assert.Equal(FitMode.OriginalSize, o.Fit);  // overriden
            Assert.True(o.DoublePage);                  // default
            Assert.False(o.RightToLeft);                // overriden, beating the metadata
        }

        [Fact]
        public void Empty_prefs_report_empty()
        {
            Assert.True(new ReaderPrefs().IsEmpty);
            Assert.False(new ReaderPrefs {DoublePage = false }.IsEmpty);
        }
    }
}

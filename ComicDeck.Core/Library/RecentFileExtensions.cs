using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Library
{
    public static class RecentFileExtensions
    {
        ///<summary> Shapes a recent file like a library item. The id is negative, so it can never math a library id.</summary>
        public static ComicListItem ToListItem(this RecentFile r) => new()
        {
            Id = -r.Id,
            FilePath = r.FilePath,
            PageCount = r.PageCount,
            FileSize = r.FileSize,
            FileModifiedUtc = r.FileModifiedUtc,
            CurrentPage = r.CurrentPage,
            Status = r.Status,
            LastReadUtc = r.LastReadUtc
        };
    }
}

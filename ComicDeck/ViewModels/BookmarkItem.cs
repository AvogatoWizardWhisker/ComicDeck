using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.ViewModels
{
    /// <summary> One row in the bookmark list. It is replaced, not edited, when its note changes. </summary>
    public sealed class BookmarkItem
    {
        public BookmarkItem(Bookmark model) => Model = model;

        public Bookmark Model { get; }
        public int Id => Model.Id;
        public int PageIndex => Model.PageIndex;
        public string? Note => Model.Note;

        public string PageText => $"Page {PageIndex + 1}";
        public string NoteText => Note ?? string.Empty;
        public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    }
}

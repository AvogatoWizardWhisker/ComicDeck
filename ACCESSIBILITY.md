# Accessibility

ComicDeck aims to provide an accessible, comfortable, and customizable comic-reading experience.

Accessibility is an ongoing part of the project's development. I welcome feedback and contributions that help make ComicDeck easier to use for everyone.

## Current Accessibility Features

### Keyboard Navigation

ComicDeck supports keyboard-based navigation and reading, allowing users to perform common reading actions without relying on a mouse.

Keyboard shortcuts are available for:

- Navigating between pages
- Scrolling through pages
- Jumping to the first or last page
- Switching between single-page and two-page layouts
- Changing reading direction
- Adjusting page fitting
- Adding bookmarks
- Adding or editing page notes
- Entering and exiting fullscreen mode

### Reading Layout

ComicDeck provides multiple reading options to accommodate different reading preferences.

**Single-page and two-page reading**

Readers can switch between displaying one or two pages at a time.

**Reading direction**

ComicDeck supports:

- Left-to-right (LTR) reading
- Right-to-left (RTL) reading

Navigation behavior adjusts to the selected reading direction.

**Page fitting and zoom**

Readers can change how pages fit within the available
reading area and zoom into pages.

### Bookmarks and Notes

ComicDeck allows readers to:

- Bookmark the current page
- Add or edit notes associated with a page

These actions are also accessible through keyboard shortcuts.

### Fullscreen Reading

Fullscreen mode can be toggled using the keyboard.

This provides a reading experience focused on the content.

### Built-in Keyboard Shortcut Reference

ComicDeck includes a keyboard shortcut help dialog.

Press `?` or `F1` while reading to display the available
shortcuts.

The dialog provides a reference without requiring users
to consult external documentation.

## Keyboard Shortcuts

The following shortcuts are available in the comic reader.

### Page Navigation

| Shortcut | Action |
|----------|--------|
| `Left` / `Right` | Scroll, then turn the page (reversed for RTL) |
| `Up` / `Down` | Scroll, then previous / next page |
| `Space` / `Page Down` | Scroll a screen, then next page |
| `Page Up` | Scroll back a screen, then previous page |
| `Home` / `End` | First / last page |
| `Mouse Wheel` | Scroll, then turn the page at the edge |
| `Shift` + `Mouse Wheel` | Scroll horizontally while zoomed |
| `Left` / `Right Click` | Previous / next page |

### Reading and Display

| Shortcut | Action |
|----------|--------|
| `D` | Toggle two-page reading |
| `S` | Shift page pairing |
| `R` | Change reading direction |
| `F` | Cycle page fitting |
| `F11` | Enter fullscreen |
| `Esc` | Leave fullscreen, then return to library |

### Zoom

| Shortcut | Action |
|----------|--------|
| `Double-click Centre` | Zoom in or out |
| `Ctrl` + `Mouse Wheel` | Zoom |
| `Drag` | Pan a zoomed page |

### Bookmarks and Notes

| Shortcut | Action |
|----------|--------|
| `B` | Bookmark the current page |
| `N` | Add or edit a note on the current page |

### Help

| Shortcut | Action |
|----------|--------|
| `?` or `F1` | Display keyboard shortcuts |

> **Note:** Some commands depend on the current reading mode, zoom level, or reading direction.

## Accessibility Limitations

ComicDeck's accessibility support is still evolving.

Keyboard navigation is available for reading operations, but comprehensive accessibility testing has not yet been documented.

The following areas require further evaluation:

- Screen reader compatibility, including Windows Narrator
- UI Automation support for custom controls
- Keyboard focus visibility and navigation order
- Windows high-contrast and contrast theme compatibility
- Windows text scaling
- Accessibility of dialogs, menus, and other interactive controls

These items are areas for evaluation, not necessarily
confirmed defects.

ComicDeck does not currently claim full compliance with
the Web Content Accessibility Guidelines (WCAG).

## Reporting Accessibility Issues

Accessibility feedback is welcome.

If you experience difficulties using ComicDeck, please
open an issue in the project's GitHub repository:

https://github.com/AvogatoWizardWhisker/ComicDeck/issues

When reporting an accessibility issue, please include:

1. A description of the problem
2. Steps to reproduce the issue
3. The expected behavior
4. The actual behavior
5. Your Windows version
6. Any assistive technology being used, if applicable

Screenshots or recordings may also be helpful, but
they are not required.

Please avoid including sensitive personal information
in public issue reports.

## Contributing to Accessibility

Contributions that improve ComicDeck's accessibility
are encouraged.

Potential contributions include:

- Improving keyboard navigation
- Adding accessible names and descriptions
- Improving screen reader compatibility
- Enhancing focus indicators
- Improving contrast and text readability
- Testing with Windows accessibility tools
- Improving accessibility documentation

For general contribution guidelines, see
[CONTRIBUTING.md](CONTRIBUTING.md).

## Accessibility Resources

- [Microsoft Windows Accessibility Documentation](https://learn.microsoft.com/windows/apps/develop/accessibility)
- [Microsoft Accessibility Testing](https://learn.microsoft.com/windows/apps/design/accessibility/accessibility-testing)
- [Web Content Accessibility Guidelines](https://www.w3.org/TR/WCAG22/)

## Commitment

Accessibility is an ongoing effort.

ComicDeck aims to improve its accessibility through continued development, testing, and community feedback.

I appreciate suggestions, bug reports, and contributions that help make the reading experience more inclusive.

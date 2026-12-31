using ComicDeck.Core.Input;

namespace ComicDeck.Pages;

/// <summary>Shared contract implemented by both the image comic reader and native text EPUB reader.</summary>
public interface IReaderHost
{
    Task CloseAsync();
    void HandleGamepadDirection(GamepadDirection direction, bool fromDpad);
    void HandleGamepadButton(GamepadButton button);
    void HandleGamepadAxes(GamepadSnapshot snapshot, double deltaSeconds);
}

namespace Salon.App.Views.Settings;

/// <summary>A Settings pane: shown in the Settings window, refreshed from the model while it is open.</summary>
internal interface ISettingsPane
{
    /// <summary>Stops listening to the model (the window closed).</summary>
    void Detach();
}

namespace WhisperDesk.App.ViewModels;

/// <summary>
/// Which group of settings the settings pane is showing. The pane was one long scroll; the
/// redesign gives it a section list (docs/redesign-theme-plan.md, stage 3), and this is the only
/// view-model state that change needs. Every setting itself is unchanged.
/// </summary>
public enum SettingsSection
{
    Transcription,
    Display,
    Shortcuts,
    Library,
    Tags,
    Voices,
    Models,
    Acceleration,
    Updates,
    Reliability,
    Storage,
    About,
}

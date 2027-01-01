/// <summary>
/// Hints for the F12 menu. It finds this class by its name and copies the fields it knows, so the name and the
/// field names must stay as they are.
/// </summary>
internal sealed class ConfigurationManagerAttributes
{
#pragma warning disable CS0649 // set where they are needed, read by the menu
    public int? Order;
    public bool? ReadOnly;
    public bool? HideDefaultButton;
    public bool? ShowRangeAsPercent;
#pragma warning restore CS0649
}

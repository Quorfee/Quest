using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Quest.App.Views;

/// <summary>Tells screen readers that a drawn control is an image, and says in words what it shows now.</summary>
internal sealed class PictureAutomationPeer(Control owner, Func<string> words) : ControlAutomationPeer(owner)
{
    private string _said = string.Empty;

    /// <summary>The picture changed, so what it says has too.</summary>
    public void Changed()
    {
        var before = _said;
        _said = words();
        if (_said != before)
        {
            RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, before, _said);
        }
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

    protected override string? GetNameCore() => _said = words();

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;
}

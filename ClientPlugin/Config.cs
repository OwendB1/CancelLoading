using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Elements;
using ClientPlugin.Settings.Tools;
using VRage.Input;

namespace ClientPlugin;

public class Config : INotifyPropertyChanged
{
    #region Options

    private bool enabled = true;
    private Binding cancelKey = new Binding(MyKeys.Escape);
    private float holdSeconds = 2f;
    private bool showHint = true;

    #endregion

    #region User interface

    public readonly string Title = "Cancel Loading";

    [Checkbox(description: "Allow cancelling a world or server load from the loading screen")]
    public bool Enabled
    {
        get => enabled;
        set => SetField(ref enabled, value);
    }

    [Keybind(description: "Key to hold on the loading screen to cancel loading and return to the main menu")]
    public Binding CancelKey
    {
        get => cancelKey;
        set => SetField(ref cancelKey, value);
    }

    [Slider(
        0f,
        3f,
        0.25f,
        SliderAttribute.SliderType.Float,
        description: "How long the cancel key must be held, so a stray key press does not cancel (0 = instant)",
        unit: "s"
    )]
    public float HoldSeconds
    {
        get => holdSeconds;
        set => SetField(ref holdSeconds, value);
    }

    [Checkbox(description: "Show the cancel hint on the loading screen")]
    public bool ShowHint
    {
        get => showHint;
        set => SetField(ref showHint, value);
    }

    #endregion

    #region Property change notification boilerplate

    public static readonly Config Default = new Config();
    public static readonly Config Current = ConfigStorage.Load();

    public event PropertyChangedEventHandler PropertyChanged;

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #endregion
}

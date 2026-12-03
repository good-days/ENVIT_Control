using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ENVIT_Control.ViewModels;

/// <summary>
/// An IPv4 address typed into four boxes, one for each number, as in the Connection Window (Plan D37; Instruction
/// v00.03.05). A box that differs from the address of the device is marked; a box that holds no number of 0 to
/// 255 is not valid, and neither is any box of an address the device would not take.
/// </summary>
public sealed class AddressFieldViewModel : ObservableObject
{
    private const int Count = 4;
    private static readonly string[] PartNames = [nameof(Part1), nameof(Part2), nameof(Part3), nameof(Part4)];
    private readonly string[] _parts = [string.Empty, string.Empty, string.Empty, string.Empty];
    private readonly Func<IPAddress?, bool> _rule;
    private readonly Action _changed;
    private IPAddress? _device;

    /// <param name="rule">True for an address the device takes in this field.</param>
    /// <param name="changed">Called after a box was changed by the user or a test.</param>
    public AddressFieldViewModel(Func<IPAddress?, bool> rule, Action changed)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(changed);
        _rule = rule;
        _changed = changed;
    }

    public string Part1
    {
        get => _parts[0];
        set => SetPart(0, value);
    }

    public string Part2
    {
        get => _parts[1];
        set => SetPart(1, value);
    }

    public string Part3
    {
        get => _parts[2];
        set => SetPart(2, value);
    }

    public string Part4
    {
        get => _parts[3];
        set => SetPart(3, value);
    }

    public EditState State1 => PartState(0);

    public EditState State2 => PartState(1);

    public EditState State3 => PartState(2);

    public EditState State4 => PartState(3);

    /// <summary>State of the address as a whole: what Apply, Save and Revert go by.</summary>
    public EditState State =>
        !TryRead(out IPAddress address) ? EditState.Invalid
        : address.Equals(_device) ? EditState.Same
        : EditState.Edited;

    /// <summary>
    /// The four boxes joined with dots. Setting it puts the numbers between the dots into the boxes; a box without
    /// a number in the text is left empty and what follows the fourth number is dropped.
    /// </summary>
    public string Text
    {
        get => string.Join('.', _parts);
        set
        {
            string[] given = (value ?? string.Empty).Trim().Split('.');
            bool changed = false;
            for (int i = 0; i < Count; i++)
            {
                string part = i < given.Length ? given[i].Trim() : string.Empty;
                changed |= part != _parts[i];
                _parts[i] = part;
            }

            if (changed)
            {
                Refresh();
                _changed();
            }
        }
    }

    /// <summary>The address in the boxes. False while a box holds no number or the device would not take the address.</summary>
    public bool TryRead(out IPAddress address)
    {
        address = IPAddress.None;
        var octets = new byte[Count];
        for (int i = 0; i < Count; i++)
        {
            if (!TryParsePart(_parts[i], out octets[i]))
            {
                return false;
            }
        }

        address = new IPAddress(octets);
        return _rule(address);
    }

    /// <summary>
    /// Takes the address of the device. The boxes show it, unless <paramref name="keepEdits"/> says that what was
    /// typed stays. The caller tells the tab afterwards.
    /// </summary>
    internal void Show(IPAddress device, bool keepEdits)
    {
        _device = device;
        if (!keepEdits)
        {
            byte[] octets = device.GetAddressBytes();
            for (int i = 0; i < Count; i++)
            {
                _parts[i] = octets[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        Refresh();
    }

    private static bool TryParsePart(string text, out byte octet)
    {
        octet = 0;
        if (!TickText.TryParseCount(text, byte.MinValue, byte.MaxValue, out int value))
        {
            return false;
        }

        octet = (byte)value;
        return true;
    }

    private EditState PartState(int index)
    {
        if (!TryParsePart(_parts[index], out byte octet))
        {
            return EditState.Invalid;
        }

        // Every box holds a number: the address is judged as a whole, and all four boxes show it.
        bool complete = _parts.All(p => TryParsePart(p, out _));
        if (complete && !TryRead(out _))
        {
            return EditState.Invalid;
        }

        return _device is not null && _device.GetAddressBytes()[index] == octet ? EditState.Same : EditState.Edited;
    }

    private void SetPart(int index, string? value)
    {
        string text = value ?? string.Empty;
        if (text == _parts[index])
        {
            return;
        }

        _parts[index] = text;
        Refresh();
        _changed();
    }

    private void Refresh()
    {
        foreach (string name in PartNames)
        {
            OnPropertyChanged(name);
        }

        OnPropertyChanged(nameof(State1));
        OnPropertyChanged(nameof(State2));
        OnPropertyChanged(nameof(State3));
        OnPropertyChanged(nameof(State4));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Text));
    }
}

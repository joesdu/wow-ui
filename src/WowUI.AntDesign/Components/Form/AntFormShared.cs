using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Standard Ant Design v5 size scale shared across Form controls (<see cref="AntInput"/>, <see cref="AntInputNumber"/>, <see cref="AntSelect{TValue}"/>).</summary>
public enum AntControlSize : byte
{
    /// <summary>Default height (<c>ControlHeight</c> = 32px default / 28px compact).</summary>
    Middle = 0,
    /// <summary>Small height (<c>ControlHeightSM</c> = 24px default / 20px compact).</summary>
    Small = 1,
    /// <summary>Large height (<c>ControlHeightLG</c> = 40px default / 36px compact).</summary>
    Large = 2
}

/// <summary>Validation and visual status applied to Ant Design Form items and controls.</summary>
public enum AntFormStatus : byte
{
    /// <summary>Normal/neutral control state.</summary>
    Default = 0,
    /// <summary>Warning amber highlight.</summary>
    Warning = 1,
    /// <summary>Error red highlight.</summary>
    Error = 2,
    /// <summary>Validated success state.</summary>
    Success = 3
}

/// <summary>
/// Zero-reflection interface implemented by form controls so <see cref="AntFormItem{TValue}"/>
/// can synchronize validation status (<see cref="AntFormStatus.Error"/>, <see cref="AntFormStatus.Warning"/>,
/// <see cref="AntFormStatus.Default"/>) directly into child controls.
/// </summary>
public interface IAntFormStatusTarget
{
    /// <summary>Current visual validation status rendered by the control.</summary>
    AntFormStatus Status { get; set; }
}

internal static class AntSelectorHelpers
{
    public static StyleSelector Classes(params ushort[] atoms)
        => new([new CompoundSelector(null, atoms, ElementStateFlags.None, null)]);

    public static StyleSelector ClassesWithState(ElementStateFlags state, params ushort[] atoms)
        => new([new CompoundSelector(null, atoms, state, null)]);
}

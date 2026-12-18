using WowUI.Reactive;

namespace WowUI.Lucide.Icons;

/// <summary>
/// Dynamic Lucide icon component rendering either a direct <see cref="Icon"/> (<see cref="LucideIconData"/>)
/// descriptor or an on-demand kebab-case <see cref="Name"/> resolved against an application-supplied
/// <see cref="LucideIconRegistry"/> subset. Never references the full icon catalog, preserving 100% Native AOT tree-shaking.
/// </summary>
public sealed class LucideIcon : LucideIconBase
{
    private LucideIconData? _icon;
    private Signal<LucideIconData?>? _iconSig;

    private LucideIconRegistry? _registry;
    private Signal<LucideIconRegistry?>? _registrySig;

    private string? _name;
    private Signal<string?>? _nameSig;

    /// <summary>
    /// Direct immutable icon geometry descriptor to render. Takes precedence over <see cref="Name"/> and <see cref="Registry"/> when non-null.
    /// </summary>
    public LucideIconData? Icon
    {
        get => _iconSig is not null ? _iconSig.Value : _icon;
        set
        {
            if (_iconSig is not null)
            {
                _iconSig.Value = value;
            }
            _icon = value;
        }
    }

    /// <summary>
    /// Optional tree-shakeable subset registry used to resolve <see cref="Name"/> when <see cref="Icon"/> is <see langword="null"/>.
    /// </summary>
    public LucideIconRegistry? Registry
    {
        get => _registrySig is not null ? _registrySig.Value : _registry;
        set
        {
            if (_registrySig is not null)
            {
                _registrySig.Value = value;
            }
            _registry = value;
        }
    }

    /// <summary>
    /// Optional kebab-case icon name or alias resolved against <see cref="Registry"/> when <see cref="Icon"/> is <see langword="null"/>.
    /// </summary>
    public string? Name
    {
        get => _nameSig is not null ? _nameSig.Value : _name;
        set
        {
            if (_nameSig is not null)
            {
                _nameSig.Value = value;
            }
            _name = value;
        }
    }

    /// <inheritdoc />
    protected override LucideIconData? IconData
    {
        get
        {
            var direct = Icon;
            if (direct is not null)
            {
                return direct;
            }

            var registry = Registry;
            var name = Name;
            if (registry is not null && !string.IsNullOrWhiteSpace(name) && registry.TryGet(name, out var found))
            {
                return found;
            }

            return null;
        }
    }

    /// <inheritdoc />
    protected override void InitializeSignals(ReactiveScheduler scheduler)
    {
        base.InitializeSignals(scheduler);
        _iconSig = new Signal<LucideIconData?>(_icon, scheduler);
        _registrySig = new Signal<LucideIconRegistry?>(_registry, scheduler);
        _nameSig = new Signal<string?>(_name, scheduler);
    }

    /// <inheritdoc />
    protected override void ClearSignals()
    {
        _iconSig = null;
        _registrySig = null;
        _nameSig = null;
        base.ClearSignals();
    }
}

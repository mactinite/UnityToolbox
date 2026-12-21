# Toolbox for Unity

A collection of utilities and reusable code I use in my prototypes and other projects. Amassed over time via tutorials and guides.

Requires Unity **6000.1+**.

# Installation

In the Package Manager (`Window > Package Manager`), click **+** and choose **Install package from git URL…** ([Unity manual](https://docs.unity3d.com/Manual/upm-ui-giturl.html)), then paste:

```
https://github.com/mactinite/UnityToolbox.git#main
```

Or add it to `Packages/manifest.json` directly:

```json
"toolbox": "https://github.com/mactinite/UnityToolbox.git#main"
```

# Modules

## Ability System (`toolbox.AbilitySystem`)

A generalized gameplay ability system in the spirit of Unreal's GAS: **tags** (ScriptableObject
assets with parent hierarchy), **attributes** (SO identities + per-owner values with
Add/PercentAdd/PercentMult/Override modifier channels), **gameplay effects**
(Instant/Duration/Infinite, periodic execution, stacking, tag granting/gating), and **abilities**
(cost + cooldown expressed as effects, tick-based lifecycle). All logic lives in plain C#
(`AbilitySystemCore`) behind a thin `AbilitySystemComponent`, so it is fully edit-mode testable —
the test suite in `Tests/` doubles as usage examples.

Games extend it through one pattern — subclass the definition with data, subclass the spec with behaviour:

```csharp
[CreateAssetMenu(menuName = "MyGame/Abilities/Fireball")]
public class FireballDefinition : GameplayAbilityDefinition
{
    public GameObject projectilePrefab;
    public override AbilitySpec CreateSpec(AbilitySystemCore owner) => new FireballSpec(this, owner);
}

public class FireballSpec : AbilitySpec
{
    public FireballSpec(FireballDefinition definition, AbilitySystemCore owner) : base(definition, owner) { }

    protected override void OnActivate()
    {
        var host = (AbilitySystemComponent)Owner.Context; // reach the scene
        // spawn projectile, then finish:
        End();
    }
}
```

Activation runs `CanActivate` (tag requirements, blocks, cooldown tag, full cost simulation),
cancels conflicting abilities, grants activation tags, commits cost + cooldown, then `OnActivate`.
Ongoing abilities get `OnTick(dt)` until they call `End()` or something `Cancel()`s them.

**Demo:** open `Samples/AbilitySystemDemo/AbilitySystemDemo.unity` and press Play — WASD to move,
Space to jump (stamina cost + cooldown), hold Shift to sprint (speed buff + stamina drain, ends on
exhaustion). The on-screen overlay shows live attributes, tags, active effects and cooldowns.
The demo needs the Input System package; the ability system itself has no dependencies.

### Authoring definitions in code

`toolbox.AbilitySystem.Authoring` builds attributes, tags, magnitudes and effects from code, for tests,
import tools and procedural content. Everything returned is an ordinary `ScriptableObject.CreateInstance`
instance. The caller owns it and destroys it, or creates it through an `AuthoringScope` that destroys
everything on `Dispose()`.

```csharp
using toolbox.AbilitySystem.Authoring;

var scope  = new AuthoringScope();                        // e.g. in [SetUp]; scope.Dispose() in [TearDown]
var mood   = scope.Attribute("Attr_Mood", min: 0f, max: 1f);
var status = scope.Tag("Status");
var sick   = scope.Tag("Sick", parent: status);           // full path "Status.Sick"

var homeless = scope.Effect(EffectBuilder.Infinite("GE_Homeless")
    .Modifier(mood, ModifierChannel.Add, -0.6f)
    .GrantTag(scope.Tag("Homeless")));

var illness = scope.Effect(EffectBuilder.Duration("GE_Illness", 48f)
    .Periodic(1f, executeOnApplication: true)
    .Modifier(mood, ModifierChannel.Add, -0.01f)
    .GrantTag(sick)
    .StackByTarget(maxStacks: 3, refreshDurationOnStack: true));

var scaled = scope.AttributeMagnitude(mood, CaptureSource.Target, CaptureTiming.OnEvaluation, coefficient: 0.5f);
```

- `EffectBuilder` covers every authored field: duration policy and duration, periodic, period and
  execute-on-application, modifiers (inline, `ScalableFloat` or a `MagnitudeCalculation`), granted,
  required, blocked, ongoing-required and remove-with tags, and stacking with refresh and reset flags.
- `Build()` returns a new asset on every call, so one builder works as a template (level curves inside
  `ScalableFloat` values are shared between builds, not copied). `WriteTo(existing)` fills an asset you
  created yourself; for saved assets, mark it dirty yourself, and note it renames the asset.
- Configurations the inspector only warns about are errors here: an Instant effect that is periodic,
  grants tags, has ongoing requirements or stacks. Bad arguments also throw: a null attribute or tag, a
  period of 0 or less, a negative or non-finite duration, or `maxStacks` below 1.
- `AbilityAuthoring` has the static factories (`Attribute`, `Tag`, `Tags`, `AttributeMagnitude`,
  `Modifier`) and setters for existing assets (`SetBounds`, `SetParent`, which rejects parent cycles up
  to `GameplayTag.MaxDepth`).
- `AuthoringScope` is for in-memory instances only; don't track assets saved through the AssetDatabase.
- Durations and periods use whatever unit you pass to `AbilitySystemCore.Tick`.
- Timers are `double`. `Tick(double)` advances them exactly; `Tick(float)` forwards to it. A timer counts as
  reached when it is within `AbilitySystemCore.TimeEpsilon` (default 1e-6 of your unit) plus 2^-24 of the
  authored duration or period of zero, because fixed steps such as 1/60 are not exact in binary and would
  otherwise fire one tick late. A period that lands inside that window re-arms to exactly one period, so
  long-running periodic effects don't drift. Keep `TimeEpsilon` well below your smallest tick: a period no
  longer than twice the tolerance gets no tolerance (so it can't loop forever), and `Tick` does not reject
  NaN. Read `ActiveGameplayEffect.RemainingTime`/`TotalTime`/`TimeUntilPeriodTick`; the float
  `RemainingDuration`/`TotalDuration` are obsolete.

### Persistence (snapshots)

`AbilitySystemCore.CaptureSnapshot(keyOf)` returns an `AbilitySystemSnapshot`: plain `[Serializable]`
data (strings, numbers, lists, no object references) that JsonUtility or Newtonsoft can write.
`RestoreSnapshot(snapshot, resolve)` loads it back. You name assets: `keyOf` turns an attribute, tag or
effect asset into a stable string key, and `resolve` turns the key back into the asset (for example
through a definition registry). `resolve` must return null for unknown keys, not throw.

```csharp
var snapshot = core.CaptureSnapshot(registry.KeyOf);
var json = JsonUtility.ToJson(snapshot);
// ...
var report = core.RestoreSnapshot(JsonUtility.FromJson<AbilitySystemSnapshot>(json), registry.Resolve);
foreach (var issue in report.Skipped) Debug.LogWarning(issue);
```

**Saved:** attribute base values; loose tags (granted directly, not by effects or active abilities) with
their counts; each active effect's definition, level, remaining and total duration, stack count, period
timer, inhibited state, its fixed modifier magnitudes, and attribute values the spec captured. Cooldowns
are effects, so they persist.

**Rebuilt, not saved:** current values, modifiers and effect-granted tags are rebuilt by re-applying the
restored effects. Restoring never re-runs Instant executions, `executeOnApplication`,
`RemoveEffectsWithTags`, application tag requirements or `MagnitudeCalculation.OnApplication`.

**Restoring onto a core that already has state:** every active effect is removed and every loose tag is
released first. Base values are then set only for attributes the core already has; attributes are never
added, and attributes not in the snapshot keep their values. Inhibition is checked once against the final
set of tags. Restore raises no `EffectApplied`/`EffectRemoved`/`EffectExecuted` events and raises
`SnapshotRestored` once at the end. Tag and attribute change events **do** fire during restore, with
in-between values: listeners that react to thresholds should ignore changes until `SnapshotRestored`.

**Unknown keys** (or keys that resolve to the wrong type) are skipped and listed in
`AbilitySnapshotReport.Skipped`; they never throw. Entries kept with a change (stack count clamped to
`MaxStacks`, magnitudes re-evaluated because the definition's modifier rows changed, timers restarted
because the duration policy changed) are listed in `Adjusted`. Capture leaves out objects `keyOf` returns
null for and reports them.

**Limitations**
- Granted abilities and active ability state are not saved; grant abilities again on load. Tags owned
  by active abilities are left alone by restore.
- Effects restore with this core as their source unless you pass `sourceKeyOf` at capture and
  `resolveSource` at restore. Unresolved sources fall back to this core (reported in `Adjusted`).
- The spec's `Instigator` is not saved; restored specs have a null instigator.
- Modifiers are re-added in active-effect order, so when several `Override` modifiers target one
  attribute, the winner after a restore can differ from the live winner.
- If `resolve` or a change callback throws, the core is left partly restored; restore again.
- Times are stored in whatever unit you pass to `Tick`.
- Snapshots carry a `version` (currently 2: timers are doubles). Version 1 snapshots (float timers) restore
  with their float values. Newer versions are loaded as far as possible and reported.

## Options (`toolbox.Options`)

Player-facing settings: a typed model, a versioned JSON file, ready-made display and quality
packs, and a skinnable uGUI menu. The game declares its options once as static fields, reacts to
them with `Bind`, and decides the arrangement and the look; the module owns persistence, the menu
building, gamepad navigation and the confirm/revert flow for display changes. The core has no
dependencies; the menu lives in its own assembly, `toolbox.Options.UI` (uGUI + TextMeshPro).

```csharp
[OptionsCatalog]
public static class MyOptions
{
    public static readonly FloatOption MasterVolume =
        new FloatOption("audio.master", 1f) { Category = "Audio", Format = OptionFormat.Percent };

    public static readonly BoolOption ScreenShake = new BoolOption("gameplay.screenShake", true);

    public static readonly EnumOption<TextSpeed> TextSpeed = new EnumOption<TextSpeed>("gameplay.textSpeed", TextSpeed.Normal);
}

// At startup (AfterAssembliesLoaded or later):
var store = OptionsStore.Default;
store.RegisterCatalog(typeof(MyOptions));
store.AddDisplay();      // display.mode / resolution / monitor / vsync / fpsCap, with their applier
store.AddQuality();      // graphics.quality from the project's quality levels
store.Load();

// Appliers: called now (or once loaded) and after every change.
MyOptions.MasterVolume.Bind(v => mixer.SetFloat("Master", ToDecibels(v)));
```

- **Options:** `BoolOption`, `IntOption`, `FloatOption` (range, step, `Percent` formatting),
  `ChoiceOption` (keyed choices, replaceable at runtime), `EnumOption<T>` (stored by name),
  `StringOption` (blobs such as input binding overrides). Metadata: `Label`, `Description`,
  `Category`, `Order`, `Flags` (`Hidden`, `DevOnly`, `Confirm`, `RequiresRestart`),
  `Presentation`, `VisibleWhen` / `EnabledWhen` / `AvailableWhen`, `LegacyIds`.
- **Store:** `OptionsStore` registers options (several catalogues can share one), loads and saves
  through an `IOptionsStorage` (`options.json` in the persistent data path by default,
  `PlayerPrefs`, or in-memory), keeps unknown keys, reads legacy ids, runs `AddMigration` steps
  up to `SchemaVersion`, and saves unsaved changes on quit.
- **Transactions:** `OptionsTransaction` stages `Confirm` options (display mode, resolution),
  applies them together, then `Commit`s or `Revert`s; appliers undo through the same `Bind`.
- **Compatibility promises:** ids are contracts, values are self-describing text (choice keys,
  enum names, never indices), missing keys keep defaults, unknown choices fall back to the
  default, unknown keys survive, renames go through `LegacyIds`, shape changes through migrations.

**Menu (`toolbox.Options.UI`).** `OptionsMenu.CreateDefault(canvas)` gives a complete, navigable
settings screen built from plain uGUI: tabs per page, scrolling rows, a description for the
selected row, Back / Reset page / Apply, and a confirm prompt with a countdown for staged
display changes. Everything in it is replaceable:

| To change | Use |
|---|---|
| Pages, sections, order, headers, spacers, extra buttons | an `OptionsLayout` built in code (`layout.Page("audio", "Audio").Section("Mix").Options(...)`) or an `OptionsLayoutAsset` edited in the inspector (ids come from a dropdown, with validation) |
| The look of every row of a kind | an `OptionsTheme` asset with your prefabs; row scripts (`ToggleRow`, `SliderRow`, `StepperRow`, `DropdownRow`, `TextRow`) wire their widgets through serialized fields |
| One option's row | the theme's per-id override, a `OptionPresentation.Custom` key, or the entry's own prefab in the layout |
| A new widget | subclass `OptionRow` (see the sample's `BlockMeterRow`) |
| Sounds, localisation, your own dialog | `IOptionsMenuFeedback`, `IOptionTextProvider`, `IConfirmPrompt` |
| Your own screen | drive `OptionsMenuBuilder` from it; `OptionsMenu` is optional |

**Key rebinding (`toolbox.Options.Input`, compiled when the Input System package is present).**
`store.AddControls(inputActionAsset, new ControlsConfig { Maps = ..., ExcludedActions = ... })` registers one
hidden `BindingOverridesOption` holding the Input System's override JSON and keeps a private rebinding copy of
the asset. `pack.AddToPage(layout.Page("controls", "Controls"))` places a `KeybindRow` per binding (composite
parts one by one) under a section per control scheme; Submit or a click listens for a key (`RebindFlow`:
cancel on Escape, mouse motion excluded, only the scheme's devices accepted, duplicates swapped, blocked or
allowed), Reset clears that binding. Live copies follow through `pack.Track(playerInput.actions)` or the
`ApplyBindingOverrides` component next to a `PlayerInput`.

**Demo:** open `Samples/OptionsDemo/OptionsDemo.unity` and press Play. It registers a catalogue plus
the display and quality packs, binds appliers (logged bottom-left), lays out four pages in code,
overrides two rows through a runtime theme, and works with keyboard, mouse and gamepad. The
edit-mode tests in `Tests/Options` double as the API reference.

## Other modules (`toolbox.Runtime`)

- **ServiceLocator** — hierarchical service container (component parents → scene → global) with bootstrappers.
- **EventBus** — static generic `EventBus<T>` for `IEvent` structs/classes from any assembly (asmdefs
  included). Each bus registers itself on first use; all buses are cleared when exiting Play mode, so it
  is safe with domain reload disabled.
- **DamageSystem** — `DamageReceiver<T>` with health, i-frames and a damage-mitigation pipeline.
- **Singleton** — `SingletonBehaviour`, persistent and regulator variants.
- **State Machine** — coroutine-based `StateMachine<T>`.
- **Extensions** — `OrNull()`, transform/vector/layer-mask/rigidbody helpers and more.
- **Attributes** — `[Layer]`, `[Scene]`, `[SortingLayer]` property attributes with drawers.

### EventBus

```csharp
public struct PlayerDied : IEvent { public int playerId; }

var binding = new EventBinding<PlayerDied>(e => Debug.Log(e.playerId)); // or new EventBinding<PlayerDied>(() => ...)
EventBus<PlayerDied>.Register(binding);
EventBus<PlayerDied>.Raise(new PlayerDied { playerId = 1 });
EventBus<PlayerDied>.Deregister(binding);
```

Handlers may register or deregister bindings (including their own) while an event is being raised.
Event types can live in any assembly: each closed `EventBus<T>` registers itself with `EventBusUtil` the
first time it is used, and `EventBusUtil.ClearAllBuses()` runs automatically when exiting Play mode in the
Editor. Call `EventBusUtil.ResetAll()` to remove every binding: in test `SetUp`/`TearDown`, or from a
`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` method if each play
session should start with empty buses. Buses are main-thread only; the registry lock only protects
bus registration.

`EventBusUtil.EventTypes` / `EventBusTypes` are read-only snapshots of the buses used so far (they used
to list every `IEvent` type found in `Assembly-CSharp`), and buses no longer log on startup or clear.

# Development

Add as an embedded package to a Unity project using git submodules:

```
git submodule add https://github.com/mactinite/UnityToolbox.git Packages/Toolbox
```

Edits made in `Packages/Toolbox` are live in the host project; commit and push from the submodule
to publish them. The edit-mode test suite (`toolbox.Tests`) appears in the Test Runner
automatically for embedded installs; for git-URL installs add `"testables": ["toolbox"]` to the
host project's `Packages/manifest.json` to see the tests.

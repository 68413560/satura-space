# Staging

A staging prefab sets up a small situation to check how one prefab behaves in it: a nested instance of the prefab under test, the floor, walls, enemies or props it needs, and a script that derives from `SaturaStaging`. A staging scene holds several staging prefabs side by side. It's a debug scene: leave it out of Build Settings.

Without Satura Space the staging script must still be a component, or the prefab and scene get a missing script: derive from `StagingBase`, an alias that is `SaturaStaging` under Satura Space and `MonoBehaviour` everywhere else, and keep the fields outside the guard so their values survive. Everything that uses Satura Space goes inside `#if UNITY_EDITOR && SATURA_SPACE` ([handles](handles.md) says why).

```csharp
using System.Collections;
using UnityEngine;
#if UNITY_EDITOR && SATURA_SPACE
using SaturaSpace;
using StagingBase = SaturaSpace.SaturaStaging;
#else
using StagingBase = UnityEngine.MonoBehaviour;
#endif

public class DoorStaging : StagingBase
{
    public Door door;
    public Walker player;

#if UNITY_EDITOR && SATURA_SPACE
    [SaturaScenario("The player walks up and the door opens")]
    IEnumerator OpensWhenPlayerWalksIn()
    {
        player.Move(Vector3.forward);
        yield return new WaitForSeconds(2);
        Check(door.IsOpen, "door open");
    }

    [SaturaScenario("Jumps again and again", Loop = true)]
    IEnumerator JumpLoop() { ... }

    [SaturaHandle("Unlocks the door")]
    void Unlock() => door.locked = false;
#endif
}
```

- A scenario is a coroutine on the staging script. It passes when it ends; a failed `Check(condition, what)` or an exception fails it. Passed checks are logged.
- Scenarios run in Play Mode with the real game code, only in the staging scene. Running one from Edit Mode enters Play first. Several staging prefabs can run at once; each one is separate.
- Running a scenario again on the same staging prefab replaces it with a fresh copy (the state it had when Play started), so every run starts clean.
- `Loop = true` makes the runner call the scenario again after each pass, on the same instance, and it resets nothing in between. Reset what you need at the top of the scenario; the user's inspector changes carry into the next pass. A failed pass is logged and the loop goes on until it is stopped.
- `[SaturaHandle]` instance methods on the staging script are handles grouped by the instance's name.
- If the staging script has its own `Awake`, it must be `protected override void Awake()` that calls `base.Awake()`, or the reset loses the scene's overrides. Put that header and `base.Awake();` inside the guard, with a plain `void Awake()` header in its `#else`.

```js
await handles.list('DoorStaging (2)')
const r = await handles.call('DoorStaging (2)/OpensWhenPlayerWalksIn')   // { status, result: 'pass' | 'fail', error, logs, video }
await handles.call('DoorStaging (2)/Unlock')
const loop = await handles.call('JumpStaging/JumpLoop')                  // returns after the first pass and keeps looping
await handles.result(loop.run)                                           // iterations, passed, failed, lastError
await handles.stop(loop.run)                                             // ends the loop and saves its video
```

## Poses

A staging script can declare key poses. They show as a `Poses` row in the Staging panel: the user picks a pose, drags its handles in the scene view, sets the timings, and uses Undo and Save there. Undo is Unity's own, so Cmd+Z in the Tuner undoes a drag too. Nothing is written until Save.

The first rule of the pose board: every handle shows its effect on the pose at once. A drag, Undo and Redo put the pose on again in the same frame, in Edit Mode and Play Mode, held, paused or playing. A value with no visible effect is a bug: the editor logs a `[poses]` warning (the user does not see it). The board's check button (`staging.poseCheck`) changes every value to its far end for a moment on its key and lists the ones that move the pose less than 3 mm. Ship a board only when the check is clean.

The user poses with IK points, group by group, and reads nothing. Build every key as a few groups of IK points on the bones:

- IK points with influence, and nothing else. On every key, put a point on each joint the user may want to place: hands, elbows, hips, chest, head, feet, knees. You decide which joints a key offers and how they are grouped (right arm, left arm, body, head, legs). A point sits on its joint as the animation leaves it, its value is the move from there (in the character's or the view's space), and `.Weighted(get, set)` gives it an influence: the share of the way the joint goes. Its tag reads `Right hand 100%`; dragging the tag sideways changes the influence. A dragged point at 0% goes to 100%. Every IK point turns too: `.Turns(() => rotation, q => ...)` adds the standard rotate rings round it (a hand or a foot turns in place, the chest and the head turn the torso and the head, an elbow or a knee turns the upper arm or the thigh).
- Points stay where the user drops them. Solve the joint onto the point (two-bone IK for arms and legs, a turn for the chest and the head); when the point is out of reach, the joint goes as far as it can (on the arm's reach, on the circle an elbow can swing on) and the point stays put. Give the handle `.Reaches(() => where the joint really is, in world space)` (NaN when unknown): the board draws a dashed line from there to the point whenever the joint falls short. Never clamp the stored value.
- Copy. `.Copies(() => its stored data, data => store it here)` lets the user copy a point from one key pose to the same handle (same group id and label) on other key poses: the toolbar's Copy to menu lists them and the copy is one undo step.
- IK points and support points come with the Points module, which goes into the game's own code: `Assets/SaturaSpace.Points` (asmdef `SaturaSpace.Points`), committed with the game, so the game plays the same in plain Unity and in its builds. When the folder is missing, ask the user, then add it with `unity.exec('Print(SaturaSpace.SaturaPointsModule.Add() ?? "added");')` (the Poses panel offers the same as Add to the game). Satura Space updates it when the project opens; never edit its files. It keeps the points in `Assets/Resources/SaturaPoints.asset`: IK points per action, key pose and joint (`SaturaPoints.Path(act, key, joint)`) in layers (one for every situation, and a situation's own value over it), and support points (`SaturaPoints.PutSpot`, `KeepSpot` once a frame puts a target where the user left it and back home when the point is removed or undone). The game's rig implements `ISaturaIkRig` (where a joint's point is measured from, how the joint reaches and turns); the module adds `group.IkPoint(id, label, path, key, joint, () => rig, layered)` (free movement, the dashed reach line, Copy to, the Global checkbox, influence, Undo) and `board.Spot(id, label, path, target, space, onSurface)` for the staging's support points (what the work goes to, where the character stands, a lever): they show on every key pose, held or not and while the loop runs, slide along the surface they sit on (or move freely with `onSurface: false`), and come with Undo. Game code uses the module with no guard; everything else of Satura Space stays inside the full guard.
- A tool in the hand is one point that moves and turns: where and how it sits relative to the hand. On a contact pose (a pickaxe's hit) the contact stays: the hand point turns the tool about it.
- Layers. A staging is one mechanic in several situations (its variants). Every IK point is global by default: one value for every situation. The tag of the selected point has a Global checkbox (`.Layers(() => isGlobal, on => ...)`): unchecked, the point keeps its own value for the situation shown, over the global one, and the game uses it wherever it meets that situation again. Something that never changes between situations (how the tool sits in the hand) has no checkbox. You set the global points first, then go through the situations one by one and give a situation its own values only where it needs them.
- No rings, no angles, no sliders, no warnings. Never put a `Number`, `Toggle`, `Angle` or `Direction` into a staging prefab's poses for something that is a pose. Times go on the strip.
- Only what applies here. A key offers the joints that move in this staging: no legs in first person, no hand point where the hand is held on a handle or a contact.
- Every point moves the pose on its key. Run `staging.poseCheck` yourself and read the `[poses]` lines in the editor log. The user never sees these.
- Camera groups: `group.ThroughEye()` makes the scene view look through `b.Eye` while the group is chosen and replays its `.OnChange` effect.

Declare them in `Poses`, inside the guard:

```csharp
protected override void Poses(SaturaPoseBoard b)
{
    b.Key("Closed").Poses(leaf);            // move and rotate the transforms; each key keeps its own pose
    b.Key("Open").Poses(leaf, handle);
}
```

Transform poses are kept per key on the staging component itself, in a serialized list (key, path under the staging root, local position, rotation, scale), and are saved with its scene or prefab. In the staging script `ApplyPose("Open")` puts one on and `BlendPose("Closed", "Open", t)` blends two.

Handles on the game's own numbers, by field path on one object:

```csharp
b.Bind(tuning);                                   // an asset or a component; paths like "wind.hand", "list[2].x"
var k = b.Key("wind", "Wind-up", "#F2A33A");      // id, title, color
k.Point("Hand", "wind.hand", shoulder);           // a Vector3 in the space of a Transform, a SaturaPoseFrame or a Func of one
k.Direction("Elbow", "wind.elbow", shoulder);
k.Angle("Tilt", "wind.tilt", 0, 90, hand);
k.Distance("Reach", "wind.reach", 0, 0.3f, hand);
k.Number("Whip", "wind.whip", 0, 2).Unit("x");
k.Toggle("Mirror", "wind.mirror");
k.Time("Swing", "wind.time");                     // seconds of the move into this key, on the pose strip
k.Group("body", "Body").Angle("Lean", "wind.lean", 0, 45, hips);
```

Values you set in space are handles in the scene view: `Point` (move arrows), `Direction` and `Angle` (rotate rings), `Distance` (one move arrow), `Surface` and `Move`. Poses use `Point` only, as IK points. `Number` and `Toggle` are not shown on the desktop board (the phone still lists them as rows).

The scene view shows one subgroup's handles at a time; the user switches subgroups in the panel, the camera moves onto what that subgroup changes. Picking a key, a subgroup or a staging clears the Tuner's object selection. A handle the user selects hides every other handle and dot until it is let go (a click on empty space, Esc, another subgroup or key). Handles that sit close together on screen go into separate subgroups, so they never cover each other: two knobs a finger apart, two angles on one arc, two distances along one ray. The board logs a `[poses]` warning for handles that do.

```csharp
var top = b.Key("top", "Top of the swing");
var fist = top.Group("fist", "Fist", "#F2A33A");
fist.Point("Fist at the top", "wind.hand", shoulder);
var aim = top.Group("aim", "Pickaxe aim", "#74C0FC");
aim.Direction("Tip points", "wind.tip", hand);                // starts at the fist knob: its own subgroup
```

- Every handle takes `get, set` lambdas in place of the path; an IK point adds `.Weighted(() => influence, v => influence = v)`. `.Hint(text)`, `.From(text)` (what its zero is, shown at the zero mark), `.Unit(unit, scale)`, `.Range(min, max)`, `.Says(() => text)`, `.OnChange(final => ...)` and `.Records(objects)` refine one.
- `Move(transform)` moves and rotates a Transform in place, `Surface(marker)` drags a marker over colliders, `group.Button(label, action)` adds a button.
- Undo and Save cover the bound object, what `Records` names, and the posed transforms. Save writes the changed assets and, in Edit Mode, the scenes that hold changed objects; Play Mode changes to scene objects are not kept.
- Labels and hints can be in the user's language. Keep them short: a handle label is a few words, the hint carries the rest.

For an animation that plays, name its loop scenario and how to hold it on a key:

```csharp
b.Loop("Loop", key => hold = key, () => heldOn);   // hold on this key (null: play on); the key it stands on now, or null
b.AddVariant("Wall"); b.AddVariant("Floor");
b.Variant = chosen; b.OnVariant = i => chosen = i;
```

The scenario stops on `hold` when it gets there. Play, Hold, next pose and speed are then in the panel. `b.Replay` plays the move into the held pose again, `b.Reached` names the last key passed, `key.After("hit")` marks a pass-through pose inside the move to another key, `key.Mark` puts a named diamond in the scene while the animation plays; clicking it holds on that key.

`FocusBounds()` on the staging script says where F and Frame put the camera for it. The default is the bounds of its renderers.

`b.Eye = () => playerCamera;` adds an eye button to the panel: while it is on, the scene view looks through that camera (position, rotation, field of view) and the handles are dragged from there. Set it for first-person animations.

## Report

A scenario can record what happened, for the panel's report and for you:

```csharp
[SaturaScenario("One jump lands on the low ledge")]
IEnumerator LandsOnLedge()
{
    Step("place");
    Track(jumper);                                     // world path, drawn in the Tuner scene view
    Place();
    yield return new WaitForSeconds(0.3f);
    Step("jump");
    jumper.Jump();
    for (float t = 0; t < 2; t += Time.deltaTime)
    {
        Plot("height", jumper.transform.position.y, 0, 2.2f);   // one chart point per call, band optional
        yield return null;
    }
    Snapshot("landed");                                // small JPEG of the staging prefab
    Metric("peak", peak, "m", 0.8f, 2.2f);             // a number; a range also makes it a Check
    Check(OnTop(ledge), "landed on the ledge");
}
```

- Times count from the start of the run, or of the pass for a loop. Call `Plot` every frame. The band is only drawn: `outside` counts the samples past it and the run still passes. Use `Check` or a `Metric` range to fail it.
- `Metric` keeps the last value per name. `prev` is the value from the previous run, or from the previous pass of a loop.
- `Track` follows the object until the run ends. `Step` starts a phase that lasts until the next one. `Snapshot` saves a 480×270 frame under `.sspace/staging/snapshots`, for panel runs too.
- Limits per run: 8 plots of 240 points per pass (longer runs are downsampled), 4 tracked objects, 16 metrics, 24 steps and 64 checks per pass, the last 5 passes of a loop, and the last 12 snapshots (older files are deleted).

`handles.call` returns the report as numbers next to `logs`:

```js
r.metrics     // [{ name, value, unit, min, max, ok, prev }]
r.series      // [{ name, samples, min, max, maxAt, last, band, outside }]
r.steps       // [{ name, t }]
r.checks      // [{ what, ok, t }]
r.snapshots   // [{ name, t, path }]
r.tracks      // [{ name, points, length, from, to }]
```

For a loop they describe the last finished pass, `reportIteration`.

## Blocks

Floors, walls, tables and any other stand-in geometry of a staging prefab always use the prototype material, never a project material. A block that stands between the camera and the subject of its own staging (`FocusBounds()`) fades away whole, with a dither, so the user sees the subject from any side. The engine warns in the console when a staging has primitive blocks without it.

```csharp
SaturaPrototype.Block("Wall", transform, new Vector3(0, 0.5f, 1), new Vector3(0.9f, 1, 0.3f), SaturaPrototype.Orange);   // a new cube (or shape: PrimitiveType.Sphere)
SaturaPrototype.Paint(existing, new Color(0.7f, 0.5f, 0.3f));                                                             // an object that already has a renderer
```

The block's colour is the `color` field of its `SaturaPrototype` component (any colour; ready ones: `Grey`, `Light`, `Dark`, `Red`, `Orange`, `Yellow`, `Green`, `Blue`, `Purple`). Use colour to tell the blocks apart by role. `cell` is the grid size in meters; `seeThrough = false` keeps a block solid. When `FocusBounds()` is not overridden, blocks are left out of it, so the subject is everything else in the prefab.

## Camera

While scenarios run, the user watches the game view, so the staging scene's camera looks from above at the staging prefabs that are running right now, framed tightly enough that the units in each one are clearly visible. Pack the staging prefabs on a dense grid with small gaps, and when a run starts or ends, move the camera to fit the bounds of the running ones; with nothing running it fits the whole grid. Scenarios don't move that camera themselves; the video of each run frames its own staging prefab with its own camera.

## Staging scenes

A project can have several staging scenes, and only the open one's staging prefabs are loaded. `handles.list()` ends with the project's staging scenes and marks the open one. To run a scenario from another scene, open it first:

```js
await unity.openScene('Assets/Staging/DoorsScene.unity')
await handles.call('SlowDoor/OpensWhenPlayerWalksIn')
```

## Runs

A staging prefab runs one scenario at a time: starting another one of the same prefab fails until the running one ends or you stop it, and `SaturaStaging.RunningScenario` names the one that runs. A failed scenario returns its result instead of throwing. A scenario's `seconds` counts game time, like its charts, so a slow editor doesn't stretch it. Every run you start records a video that frames its staging prefab: `video` is the file, ready for a report `<Video>`. Each video renders an extra camera every frame, so many runs at once slow each other down. `{ video: false }` skips it, for runs where you only need the numbers:

```js
const names = ['Duel/HoldsLine', 'Duel/Flank', 'Crowd/Corpses']
const runs = await Promise.all(names.map((n) => handles.call(n, { video: false })))
return runs.map((r, i) => ({ name: names[i], result: r.result, metrics: r.metrics }))
```

 A loop's video covers the whole loop and is saved when it stops. While several scenarios run, each run gets the lines logged inside its own scenario, plus every game log from that time.

The user runs scenarios from the Staging panel in the Tuner (the Staging button next to Animation): ▶ per scenario and ✓ or ✗ for the last run. The panel shows the selected scenario's report, draws its tracked path in the scene view, and its header switches between staging scenes. The user's runs record no video and leave their camera alone; a video link shows only for runs you started.

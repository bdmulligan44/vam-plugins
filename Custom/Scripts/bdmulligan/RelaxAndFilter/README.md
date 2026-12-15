# bdmulligan.RelaxAndFilter — clean up Timeline animations in Virt-a-Mate

**1 beta.** Bug reports are welcome in
[Issues](https://github.com/bdmulligan44/vam-plugins/issues).

Relax and Filter cleans up Timeline animations on a Person.

- **Filter** rebuilds a clip onto an even grid of keys and deletes the keys in between. A
  baked clip with a key on every frame becomes something you can edit by hand.
- **Relax** then goes key by key. The controllers you choose hold, everything else goes Off
  and settles under physics, and the plugin keys where the body landed.

Each has its own Undo.

Walkthrough video: <https://youtu.be/iIODwZ12kq0>

**Needs [Timeline](https://hub.virtamate.com/resources/timeline.94/) by AcidBubbles** on the
same Person. It isn't bundled.

## Install

1. Download the repo from its [front page](https://github.com/bdmulligan44/vam-plugins)
   (**Code → Download ZIP**).
2. Copy the `Custom` folder from inside the zip into your VaM folder, next to `VaM.exe`.
   The plugin ends up at `Custom/Scripts/bdmulligan/RelaxAndFilter/RelaxAndFilter.cs`.
3. In VaM, select a Person that has Timeline → **Plugins** → **Add Plugin** → pick
   `RelaxAndFilter.cs`.

## Use

1. Unlock Timeline.
2. Click **Refresh clips** and pick your clip.
3. **Filter:** pick a **Grid** (0.1, 0.2, 0.5 or 1.0 seconds) and **Targets**, then click
   **Run**. Selected works on the rows you've selected in Timeline. All works on every
   controller in the clip. It keys the clip at every grid step, then deletes the off-grid
   keys. **Verify** logs how far the result drifts from the original.
4. **Relax:** tick what should hold: Head, Hip, Hands, Feet, Elbows, Knees. Hands and feet
   can use Comply instead of On. Set **Settle** (2 s by default), then click **Relax**. At
   each key, every other controller in the clip goes Off, the body settles for the Settle
   time, and every managed controller is keyed.
5. Play it back in Timeline. If you don't like the result, use **Undo last run** (Filter)
   or **Undo relax**.

## Known limits

- It's a beta.
- Person atoms with Timeline only. Add the plugin to the Person whose Timeline it edits.
- Unlock Timeline before you run it.
- Each clip name must be unique across segments and layers.
- Relax stops at 60 keys unless you tick **Allow more than 60 stops**. Every stop waits out
  the settle time, so long clips take a while.
- Undo keeps one backup, and running Relax replaces Filter's. Save the scene before a big run.

## Credits

Works with **Timeline** by **AcidBubbles** (required, not bundled):
<https://hub.virtamate.com/resources/timeline.94/>

## Licence

[CC BY 4.0](LICENSE). You can share and adapt it, including in your own releases, as long
as you credit the author.

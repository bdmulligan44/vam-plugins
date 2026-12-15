# bdmulligan.ExpressionStack — trigger-driven facial emotions for Virt-a-Mate

**1 (beta).** This is the source of the package on the Hub,
[ExpressionStack](https://hub.virtamate.com/resources/70875/). Bug reports are welcome in
[Issues](https://github.com/bdmulligan44/vam-plugins/issues).

ExpressionStack gives a Person trigger-driven facial emotions. You build up to 6 named
states (Happy, Smug, WelcomeBack, whatever your scene needs). Each state has 3 intensity
levels with 3 morph variations each. Level 1 cycles on its own. Levels 2 and 3 are pushes
that settle back to Level 1, and each level has its own hold and blend times.

Every state becomes a trigger action, so UI buttons, Timeline or any VaM trigger can drive
the face. States are saved as templates: CSV files you can edit in Excel. You can export and
import single states to mix them between templates.

Walkthrough video: <https://youtu.be/66gucvrBspQ>

## Hub package or this folder?

- **Building a scene to release:** use the Hub package, `bdmulligan.ExpressionStack.1`.
  Your scene then lists it as a dependency, and players get it automatically.
- **Reading or changing the code:** use this folder. A scene saved with the loose copy
  points at `Custom/Scripts/...`, and other players won't have that path.

## Install (loose copy)

1. Download the repo from its [front page](https://github.com/bdmulligan44/vam-plugins)
   (**Code → Download ZIP**).
2. Copy the `Custom` folder from inside the zip into your VaM folder, next to `VaM.exe`.
   The plugin ends up at `Custom/Scripts/bdmulligan/ExpressionStack/`.
3. In VaM, select a Person → **Plugins** → **Add Plugin** → pick `ExpressionStack.cslist`.

## Use

1. Add the plugin to a Person atom.
2. Pick a template, or build one.
3. Fire the state actions from any trigger:
   - `Set State: <name>` starts that state at Level 1.
   - `Push: <name> 2` and `Push: <name> 3` push to a higher level, which settles back
     to Level 1.
   - `Set State: None` fades the expression out.

Templates are saved in `Saves/PluginData/ExpressionStack/templates` and single states in
`Saves/PluginData/ExpressionStack/states`.

**Tip:** name templates after the character they were built for (for example
`Mia_WelcomeBack` rather than `WelcomeBack`). Templates match morphs by name, so a
template made on a female character will also load on a male character, and it will look
different there.

## Known limits

- It's a beta. Details may change in later versions.
- It ships with no expressions. A new plugin starts with one empty state, `Neutral`, and
  you build the faces.
- A template holds at most 6 states, and templates can't be swapped while a scene runs.
- There's no button to add or rename a state. Edit the template CSV and load it. A
  trigger bound to an old name stays bound but does nothing until you pick it again.
- It turns off Auto Expressions on that Person while it runs, and restores the setting when
  the plugin is removed.
- Don't run it alongside another expression plugin on the same Person. They fight over the
  same morphs.
- Person atoms only. A scene always starts at None. Triggers fired during a blend are
  dropped, not queued.
- Lip-sync keeps working on a Person running ExpressionStack. How expressions look while
  the character speaks hasn't been checked, so leave mouth and jaw morphs out of a talking
  character's states.

## Credits

Inspired by **VamTimbo**'s ExpressionRandomizer (CC BY). Timbo's credits, passed on:
**extraltodeus** for the original plugin idea, **Everlaster**, **AcidBubbles** for UI
inspiration, and **Juno** and **Hazmhox** for testing and ideas.

## Licence

[CC BY 4.0](LICENSE). You can share and adapt it, including in your own releases, as long
as you credit the authors above.

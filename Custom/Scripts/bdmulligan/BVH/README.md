# bdmulligan.BVH — BVH import and export for Virt-a-Mate

**1.0.0 beta.** The basics work; the UI is plain on purpose. Bug reports are welcome in
[Issues](https://github.com/bdmulligan44/vam-plugins/issues).

BVH files from Cascadeur and other tools tend to land wrong in VaM: twisted limbs
and an offset pose. The cause is the rest pose. The BVH bind pose and VaM's rest
pose differ, so the plugin compensates for that per bone before applying each
frame's rotation.

BVH is right-handed and Unity is left-handed. The conversion between them gives
the same result as the original ElkVR plugin. It is written differently here, but
it was never the problem.

It also goes the other way. Bake an animation onto a Person, then **Export BVH** to take
it into Cascadeur or another tool.

## Install

1. Download the repo from its [front page](https://github.com/bdmulligan44/vam-plugins)
   (**Code → Download ZIP**).
2. Copy the `Custom` folder from inside the zip into your VaM folder, next to `VaM.exe`.
   The plugin ends up at `Custom/Scripts/bdmulligan/BVH/BVH.cs`.
3. In VaM, select a Person → **Plugins** → **Add Plugin** → pick `BVH.cs`.

## Use

**Import**

1. **Select BVH File** and choose your `.bvh`.
2. **Play** to preview it. Play Mode sets once, loop, or ping-pong.
3. **Bake** records it onto the Person so it saves with the scene.

If the character faces the wrong way or sits off the floor, use **Hip X/Y/Z Rotation**
and **Root Position X/Y/Z**. **Skip T Pose** skips a T-pose first frame.

**Export**

1. Bake an animation onto the Person, either with **Bake** or with **Bake from
   Timeline**. Bake from Timeline needs the Timeline plugin on the same atom.
2. **Export BVH** and choose where to save. Every Person with a baked clip is exported,
   one file each.

## Known limits

- Built for VaM's standard male and female Person.
- Only the hip carries position. Every other joint is rotation only.
- Bake from Timeline adds about half a second to the end of the clip.

## Credits

This is a fork. The hard parts started with other people's work:

- **ElkVR**, the original BVH Player, with extensions by **VRAdultFun**. CC BY 3.0.
- **Eosin**: the export rest-pose compensation is adapted from Eosin's VRRenderer.
  CC BY-SA.

Changes in this fork: per-bone rest-pose compensation on import, frame-accurate
bake and export timing, BVH export, and a trimmed UI.

## Licence

[CC BY-SA 4.0](LICENSE). You can share and adapt it, including in your own releases,
as long as you credit the authors above and release your changes under the same
licence.

<div align="center">

![Kawaii Studio Banner](References/banner.png)

# KS Unity Tools

### Professional VRChat Avatar & Content Creation Suite

[![Version](https://img.shields.io/github/v/release/kawaiistudio/KSUnityTools?style=for-the-badge&color=7c3aed&label=version)](https://github.com/kawaiistudio/KSUnityTools/releases/latest)
![Unity](https://img.shields.io/badge/Unity-2022.3_(2019.4+)-ff4757?style=for-the-badge)
![VRChat](https://img.shields.io/badge/VRChat-SDK_3-00ff41?style=for-the-badge)
![License](https://img.shields.io/badge/license-MIT-7c3aed?style=for-the-badge)

**A complete toolkit for optimizing, converting, securing and exporting VRChat avatars — all from within Unity.**

## ⬇️ Install in one click

[![Add to VCC](https://img.shields.io/badge/ADD%20TO-VRCHAT%20CREATOR%20COMPANION-00ff41?style=for-the-badge&labelColor=1a1a2e)](https://kawaiistudio.github.io/KSUnityTools/add.html)
[![Download unitypackage](https://img.shields.io/badge/OR%20DOWNLOAD-.UNITYPACKAGE-7c3aed?style=for-the-badge&labelColor=1a1a2e)](https://github.com/kawaiistudio/KSUnityTools/releases/latest/download/KSUnityTools.unitypackage)

[All the tools](#all-the-tools) · [Features](#features) · [Install](#installation) · [Usage](#usage) · [Requirements](#requirements) · [Changelog](#changelog) · [Contributing](#contributing)

</div>

## What's new

<table>
<tr>
<td colspan="2" align="center" valign="top">
<a href="#radial-menu-builder-new-in-329"><img src="screenshots/radial-menu-builder.webp" alt="Radial Menu Builder" width="100%"/></a><br/>
<b><a href="#radial-menu-builder-new-in-329">Radial Menu Builder</a></b> <code>NEW in 3.29</code> by WiLLi<br/>
Your avatar's menu, built and tested on the wheel of the game, without Play mode.
</td>
</tr>
<tr>
<td width="50%" align="center" valign="top">
<a href="#ik-grab-new-in-328"><img src="screenshots/ik-grab-card.webp" alt="IK Grab" width="100%"/></a><br/>
<b><a href="#ik-grab-new-in-328">IK Grab</a></b> <code>NEW in 3.28</code><br/>
Your friends grab your avatar by the head, the hands, the feet or the torso, and pose you.
</td>
<td width="50%" align="center" valign="top">
<a href="#clothes-slide-new-in-324"><img src="screenshots/clothes-slide.webp" alt="Clothes Slide" width="100%"/></a><br/>
<b><a href="#clothes-slide-new-in-324">Clothes Slide</a></b> <code>NEW in 3.24</code><br/>
Grab a stocking, a sleeve or a glove by its hem and pull it down, in VR.
</td>
</tr>
<tr>
<td width="50%" align="center" valign="top">
<a href="#skin-touch-new-in-323"><img src="screenshots/skin-touch.webp" alt="Skin Touch" width="100%"/></a><br/>
<b><a href="#skin-touch-new-in-323">Skin Touch</a></b> <code>NEW in 3.23</code><br/>
Press the skin and it gives way, on the shader the avatar already uses.
</td>
<td width="50%" align="center" valign="top">
<a href="#clothes-folds-new-in-323"><img src="screenshots/clothes-folds.webp" alt="Clothes Folds" width="100%"/></a><br/>
<b><a href="#clothes-folds-new-in-323">Clothes Folds</a></b> <code>NEW in 3.23</code><br/>
Clothes that crease where the body bends, and smooth out when it straightens.
</td>
</tr>
</table>

## All the tools

| For VRChat avatars | |
|---|---|
| **[Radial Menu Builder](#radial-menu-builder-new-in-329)** | The avatar's menu built and tested on the wheel of the game, by WiLLi |
| **[IK Grab](#ik-grab-new-in-328)** | Friends grab you and pose you, with a GRAB button in the avatar's menu |
| **[Skin Touch](#skin-touch-new-in-323)** | The skin gives way under a hand |
| **[Clothes Folds](#clothes-folds-new-in-323)** | Clothes crease where the body bends |
| **[Clothes Slide](#clothes-slide-new-in-324)** | Sleeves, gloves and stockings you pull by hand |
| **[PC to Quest Converter](#pc-to-quest-converter-new-in-319)** | A Quest version of your PC avatar |
| **[Menu Colorizer](#menu-colorizer-new-in-32)** | Colours and gradients for the text of your menus |
| **[KS Anti-Rip](#ks-anti-rip)** | Your avatar ships scrambled against ripping. Needs the Kawaii Studio app and a paid plan |
| **[NSFW Detector](#nsfw-detector)** | Finds adult content in an avatar and marks the avatar for it before the upload |
| **[Tail Animator to PhysBones](#tail-animator-to-physbones)** | Tail Animator tails turned into VRChat PhysBones |
| **[Ultimate Constraint Tool](#ultimate-constraint-tool)** | Copies the constraints of an avatar onto another one |
| **[Contact Scanner](#contact-scanner)** | Everything on your avatar that reacts to touch |

| For any project | |
|---|---|
| **[Studio Manager](#studio-manager)** | Every tool in one window, with one-click updates |
| **[Desktop Avatar](#desktop-avatar-new-in-326)** | Your avatar alive on your own desktop |
| **[Kawaii Studio Link](#kawaii-studio-link-new-in-35)** | Unity and the Kawaii Studio app, connected |
| **[Prefab Optimizer](#prefab-optimizer)** | A lighter avatar, without anyone noticing |
| **[Video Animator](#video-animator)** | A video turned into an animation |
| **[GLB to FBX Converter](#glb-to-fbx-converter)** | GLB models turned into FBX |
| **[Texture Asset To PNG](#texture-asset-to-png-new-in-37)** | The textures of a repaired project made editable, then put back |
| **[Missing Script Remover](#missing-script-remover-new-in-322)** | Removes the missing scripts that stop an upload |
| **[Mesh Bone Extractor](#mesh-bone-extractor-new-in-329)** | Hair, clothing or a prop taken out of an avatar with only its bones, by WiLLi |
| **[Transform Mirror](#transform-mirror-new-in-329)** | A pose or an object copied to the other side of an avatar, by WiLLi |
| **[Controller To Anim](#controller-to-anim)** | Several states of a controller baked into one animation |
| **[Kawaii Exporter](#exporter)** | A tidy .unitypackage with everything it depends on |

## Features

<sub>The window images below are drawn from each tool's interface code, with a sample avatar.</sub>

---

### Studio Manager
> Central hub for all Kawaii Studio tools — install, update, and launch everything from one window.

- One-click update from GitHub Releases (auto-backup + rollback on failure)
- Overview of installed tools & shaders with version tracking
- Quick-launch buttons for every tool
- 7 languages: English, Français, Deutsch, Español, Русский, 中文, 日本語

<div align="center">
<img src="screenshots/studio-manager.webp" alt="Studio Manager" width="620"/>
</div>

---

### Desktop Avatar `NEW in 3.26`

Your avatar walks, sits on your windows, dances and talks to you on your own desktop, with its shaders, hair and menu.

- **One big switch** at the top of the Studio Manager and of the Kawaii Studio Link window: turn DESKTOP AVATAR on, press **PUT ON MY DESKTOP**
- **See it before the build**: its picture, and a list of what works (blink, mouth, PhysBones, menu, shaders, weight). A blink or a mouth that is not found can be chosen from a list
- **Your tools run on a copy** (VRCFury, Modular Avatar...); your scene is never touched
- **Dances, gestures and packs**: turn a humanoid animation into a dance, or a folder into one pack to share

<div align="center">
<img src="screenshots/desktop-avatar.webp" alt="Desktop Avatar" width="620"/>
</div>

---

### Kawaii Studio Link `NEW in 3.5`
> This Unity project and the Kawaii Studio app, linked on your PC.

- **Connect once** in `Kawaii Studio > Kawaii Studio Link`: the project pairs with the running app and links itself again each time it opens. The window shows the app's version, your account and its level
- **Open in Unity**: in the app's Scene Editor, this button repairs the open avatar or world into a full Unity project of its own, in the folder you choose, adds it to the app's Unity Manager and opens it in Unity
- **Test in Kawaii Studio**: builds the selected avatar (or the open world scene) and opens it in the app's Scene Editor, already playing. A world starts on the Photon sim with simulated players
- **Part of KS Unity Tools** (one package again since 3.20; from 3.6 to 3.19 it was a second package, `com.kawaiistudio.link`, which KS Unity Tools 3.20 removes from a project by itself). Avatar **and world projects** install KS Unity Tools; in a world project the avatar tools stay off. The Kawaii Studio app installs the right one into the Unity projects it makes (GET UNITY PROJECT), and such a project links itself on its first open
- Local only: the link uses the app's bridge on `127.0.0.1` with a pairing secret only programs on your PC can read, so a web page can never drive it. The server still decides what your account can open

<div align="center">
<img src="screenshots/kawaii-studio-link.webp" alt="Kawaii Studio Link" width="620"/>
</div>

---

### PC to Quest Converter `NEW in 3.19`
> A Quest (Android) version of your PC avatar in one click.

- `Kawaii Studio > VRC > PC to Quest Converter`: pick the avatar, **MAKE THE QUEST VERSION**. Your PC avatar is not changed (a converted copy is made beside it, the PC one is only hidden; one Undo brings everything back)
- VRChat's own performance rank on PC and on Quest, before and after
- **Switch Unity to Android** and **Open the VRChat SDK** from the same window; the Quest version keeps the PC avatar's ID
- Engine: [VRCQuestTools](https://github.com/kurotu/VRCQuestTools) by kurotu (MIT), carried under Kawaii Studio names so it never collides with an installed VRCQuestTools, plus our fixes (old lilToon, masked emission, colours under other names, Kawaii Studio shaders)
- Needs Unity 2022.3 + VRChat Avatars SDK 3.9 or newer (switched off anywhere else)

<div align="center">
<img src="screenshots/pc-to-quest.webp" alt="PC to Quest Converter" width="620"/>
</div>

---

### Texture Asset To PNG `NEW in 3.7`
> Make the exact `.asset` textures of a VRChat Archive repaired project editable, and put them back.

- A full repair keeps compressed textures as `.asset` files holding the original data. **Convert** swaps the ones you pick for an editable PNG (EXR for HDR), from the project's `Editable Textures` folder with its original import settings, or decoded from the texture itself
- **Materials stay linked**: same GUID, nothing to reassign
- **Back to exact** restores the original `.asset`. Nothing is deleted: everything that moves goes to `Assets/Kawaii Studio/Backups~`
- Right-click a texture: **Kawaii Studio > Convert Texture Asset to PNG** / **Texture Back to Exact**

<div align="center">
<img src="screenshots/texture-asset-to-png.webp" alt="Texture Asset To PNG" width="560"/>
</div>

---

### Missing Script Remover `NEW in 3.22`
> A missing script stops an avatar upload. This removes them.

- **At upload, by itself**: the copy VRChat uploads is cleaned. Your scene and prefabs do not change. It can be turned off in the window
- **In the project, when you ask**: scan the open scenes and every prefab, see the list, remove them in one click. The scene and prefab files are copied to `Assets/Kawaii Studio/Backups~` first
- A script is also missing while its package is not installed (VRCFury, Modular Avatar, Dynamic Bone...). Install the package before you remove anything

---

### Radial Menu Builder `NEW in 3.29`
> Your avatar's menu, built and tested on the wheel of the game.

**Created by WiLLi**, developer at Kawaii Studio.

- **Drag an object onto the wheel**: its button, its parameter and its animator layer are made for you. Drop it on an existing toggle to add it there, shown or hidden when the toggle is on
- **Pages, icons, buttons, dials and sticks**: move them, rename them, send them to another page. The 256 bits of parameter memory are counted as you go
- **Test on the avatar**: click the wheel as in the game and watch your avatar in the Scene view, without entering Play mode. Everything goes back as it was afterwards
- **Presets**: save a whole menu in one small file, put it on another avatar, as its menu or as a submenu
- **Your own animator layers are safe**: the tool only writes to the layers it made. Every action is one Ctrl+Z
- Right-click an object in the Hierarchy: **Kawaii Studio > Add a Toggle to the Radial Menu**

<div align="center">
<img src="screenshots/radial-menu-builder.webp" alt="Radial Menu Builder: the menu of an avatar on the wheel of the game" width="820"/>
</div>

---

### Mesh Bone Extractor `NEW in 3.29`
> Take hair, a piece of clothing or a prop out of an avatar, with only the bones it uses.

**Created by WiLLi**, developer at Kawaii Studio.

- Choose the avatar (or right-click it in the Hierarchy: **Kawaii Studio > Extract Mesh and Bones**), tick the meshes, **EXTRACT TO THE SCENE** or **EXTRACT AND SAVE A PREFAB**. The original is never changed
- Its PhysBones, Dynamic Bones, colliders and constraints come along, with what they need from the rest of the avatar if you ask for it
- One object that shares its bones, or one object for each mesh. The kept bones are shown in the Scene view
- What had to stay on the original is named in the result, never dropped in silence

<div align="center">
<img src="screenshots/mesh-bone-extractor.webp" alt="Mesh Bone Extractor" width="570"/>
</div>

---

### Transform Mirror `NEW in 3.29`
> Copy a pose or an object to the other side of an avatar.

**Created by WiLLi**, developer at Kawaii Studio.

- **Mirror a pose**: pose the left hand, the right one follows, fingers included. Once, or live while you move it. Exact even when the two bones do not point the same way
- **Mirrored copy of an object**: an earring, a glove or a weapon placed on one side is copied to the other, under the matching bone, with its name changed from left to right
- Right-click an object in the Hierarchy: **Kawaii Studio > Mirror to the Other Side**

<div align="center">
<img src="screenshots/transform-mirror.webp" alt="Transform Mirror" width="570"/>
</div>

---

### Skin Touch `NEW in 3.23`
> Press the skin and it gives way, on the shader the avatar already uses.

- **One button**: the avatar, its body and its skin are found by themselves. Choose Firm, Natural or Soft, and upload as usual
- The skin goes in where a hand presses it, comes back when the hand leaves, and lights up softly
- In the advanced settings: depth, width, elasticity, rise around the finger, light and tint
- Choose the parts that can be pressed (head, torso, arms, legs), and by whom: other players, your own hands, or both
- Hands stay almost hard, like real ones; a slider makes them softer. Your own hands never press themselves
- **Try it with the mouse, without Play mode**: one button, then move the mouse over the skin in the Scene view. Hold the left button to press harder. How soft it is and the pose are right there, next to the avatar
- Something does not give way? Its name shows under the mouse: click it to make it soft too
- A **VRC Contact Sender** you put in the scene (tag Finger or Hand) presses the skin as well, as long as it is not on the avatar itself
- Works with **Poiyomi (locked or not), lilToon, Standard** and other avatar shaders. The effect goes into the copy VRChat uploads: your materials and shaders do not change
- PC only. Needs the VRChat avatars SDK 3.10.6 or newer (Material Contacts)

<div align="center">
<img src="screenshots/skin-touch.webp" alt="Skin Touch: one button, and how soft the skin is" width="620"/>
</div>

---

### Clothes Folds `NEW in 3.23`
> Clothes that crease where the body bends, and smooth out when it straightens.

- **One button**: the clothes and their fabric are found by themselves, also those you add later. Choose Subtle, Normal or Strong
- Folds at the **knees, hips, waist, elbows and shoulders**, drawn from the pose: no animation, no synced parameter, no normal map to paint
- **Cotton, tights, latex, leather** or your own settings, for each material, with an optional mask
- **See the folds on a pose** in one click: stand, sit or crouch
- Same shaders, same rules as Skin Touch. A pass with a geometry or tessellation stage (fur, for example) has the touch but not the folds

<div align="center">
<img src="screenshots/clothes-folds.webp" alt="Clothes Folds: one button, and how strong the folds are" width="620"/>
</div>

---

### Clothes Slide `NEW in 3.24`
> Grab a stocking, a sleeve or a glove by its hem and pull it down the leg or the arm, in VR.

- **Put the `Clothes Slide` prefab in your avatar**: it finds the garments and sets itself up, and again for clothes you add later. Or press the button in its window. What can slide is painted on the avatar: tick what you want, left and right on their own. Several outfits, single-mesh outfits and Modular Avatar outfits included
- **Nothing in your avatar changes**: PhysBones, constraints, controller and menu are added when you upload and in Play mode. If you want the files, one button makes a ready copy of the avatar with **one `.anim` per arm or leg**
- **Your own hands take it anywhere near the edge**: close your hand on the fabric and pull, there is no small ball to find. Other players pull the ball
- **Try it with the mouse, without Play mode**: one button, then drag the purple balls in the Scene view. Or in Play mode, with VRChat's own physics (advanced settings)
- **Real fabric**: the folds come from a cloth simulation. The fabric bunches in soft rolls under the hand, and the rest of the garment stays smooth and in place until the roll reaches it. Thin, soft or thick
- **It finds the garments by their shape**, whatever their name, and fits the folds to your own body and clothes: nothing to draw, no blend shape to make
- The fabric stays outside the skin, stops at the wrist or the ankle, and **follows the knee and the elbow** when they bend. Chains, gems and bows hang over the folds
- **Wide sleeves**: the narrow part gathers under the frill, the wide cuff keeps its shape and still swings. Skin the avatar hides under the garment comes back when it is uncovered
- It follows the hand and stays where you leave it: **the position is saved**. Or it goes back when you let go, as you choose. Other players can pull and place it too, or only you
- Not pulled, the garment has **exactly the shape it had**. It keeps its renderer and its material slots, so the avatar's own toggles, colours and effects still work
- **A sub-menu in the avatar**: RESET, everything on/off, a slider for each arm and leg, a switch for each garment. A slider uses 8 bits of synced parameters, a switch 1
- For sleeves, gloves, socks and stockings: garments stay on, and tops, skirts and trousers are left alone
- PC only. It adds triangles to the garment (about 10,000 for a long stocking, more for a detailed sleeve). Does not work together with KS Anti-Rip yet: a protected avatar is uploaded protected, without the slide

<div align="center">
<img src="screenshots/clothes-slide.webp" alt="Clothes Slide: the sleeves and stockings found on the avatar" width="620"/>
</div>

---

### IK Grab `NEW in 3.28`
> Your friends grab your avatar by the head, the hands, the feet or the torso, and pose you.

- **One button, on any humanoid avatar**: "Turn it on", then upload as usual. Or drop the `IK Grab` prefab in your avatar. The bones, the sizes and the menu are found by themselves
- **A GRAB button in the avatar's menu**, with its three switches: **Grab** (everything on or off), **Pose** (a limb stays where it was left, and goes back when you turn it off), **Torso** (taken by the belly or the hips, the whole body goes with the hand)
- **The clothes follow**, also wide sleeves that hang on the shoulder and only follow the arm by their physics
- **Choose what can be taken** on the little figure or in the Scene view, and **try it with the mouse** in Play mode, with VRChat's own physics
- **Nothing in your avatar changes**: 7 PhysBones, 27 constraints and 3 bits of synced parameters are added to the copy that is uploaded
- An avatar that already has another grab system keeps it. PC only

<div align="center">
<img src="screenshots/ik-grab.webp" alt="IK Grab: what friends can take, and the GRAB button of the avatar's menu" width="620"/>
</div>

---

### Menu Colorizer `NEW in 3.2`
> Colourful VRChat Expressions Menus in one click: gradients, rainbow text, bold and size, with a live preview of the radial menu.

- **One click** — pick a look (Rainbow, Candy, Neon, Sunset, Ocean, Sakura, Fire, Ice, Galaxy, Toxic, Gold, Pastel) and every button of every sub-menu gets coloured
- **Live radial preview** drawn like VRChat's menu — click a button to edit it, double-click a sub-menu to open it
- Per button: solid colour, two-colour gradient, rainbow, bold, italic, text size, multi-line labels
- Only button names are written (TextMeshPro rich text) — parameters, icons and sub-menu links are never touched
- One Ctrl+Z undoes everything; **Remove all colours** brings back the plain names
- Right-click any Expressions Menu asset → **Kawaii Studio → Colorize VRChat Menu**

<div align="center">
<img src="screenshots/menu-colorizer.webp" alt="Menu Colorizer" width="620"/>
</div>

---

### Prefab Optimizer
> Make an avatar lighter without anyone noticing: Light, Balanced or Maximum, with a **Visual impact** badge (none / slight / noticeable, and why) before anything runs.

- **Textures by role** — main colour and normal maps stay at 2048 in Balanced (what avatars ship with); masks, details and other secondary maps go to 1024; uncompressed images get compressed; crunch 90, never on a normal map. Size always derives from the source image (never halved twice, never enlarged); 256 px and smaller, ramps, lookup tables, matcaps and sprites are left alone
- **Polygons** — reduction that only folds edges onto existing vertices: faces and blendshapes, UV seams, open borders and material edges are never touched, a tight error ceiling (0.15 % of the mesh at 75 %) stops a mesh before its shape would change, meshes under Cloth are skipped, and **every reduced mesh is verified** against its source before it is used. The triangle counts shown are the real ones
- **Audio** — Vorbis at the chosen quality; Balanced keeps channels and rate; only ever smaller
- **Unused blendshapes** — proven unused by every controller and clip referenced anywhere on the avatar (Modular Avatar, VRCFury, Gesture Manager included); visemes, eyelids, animated, weighted, MMD and `vrc.` ones always kept
- Live tiles (texture memory, download, triangles, audio), role badges, search and "changed only" in the per-item list, per-item overrides
- Never overwrites your avatar: lighter meshes are new files used by a copy named "… (Optimized)"; texture / sound import settings (project-wide) are saved first and can be restored

<div align="center">
<img src="screenshots/prefab-optimizer.webp" alt="Prefab Optimizer" width="620"/>
</div>

---

### Video Animator
> Convert videos into lightweight texture atlas animations — no VideoPlayer needed.

- FFMPEG-powered video to texture atlas pipeline
- Built-in **KSVideoDecoder** shader for atlas playback
- Custom frame rate, resolution, time range & atlas size (up to 8192px)
- Auto-generates prefab, material, animation controller & AudioClip
- PNG (Crunch) or JPEG output with quality control
- Organized per-video output folders

<div align="center">
<img src="screenshots/video-animator.webp" alt="Video Animator" width="570"/>
</div>

---

### GLB to FBX Converter
> Import GLB/GLTF models from Booth, Gumroad, etc. as Unity-ready FBX files.

- Auto-detects Blender from Registry, PATH, Steam & standard install locations
- Principled BSDF → Unity material mapping (BaseColor, Normal, Metallic, Roughness, Emissive)
- Embedded texture extraction to organized `Textures/` subfolder
- Live Blender output streaming in the console

<div align="center">
<img src="screenshots/glb-to-fbx.webp" alt="GLB to FBX Converter" width="615"/>
</div>

---

### NSFW Detector
> Heuristic content scanner for VRChat avatar compliance.

- Keyword scan (GameObjects, meshes, blendshapes, materials, textures)
- Blendshape pattern matching (hole, penetrate → High flag)
- Skin-tone texture analysis (70% threshold)
- One-click **AUTO-SET**: marks avatar Private + adds `content_sex` / `content_adult` tags
- [Demo video](https://youtu.be/H9snke59njA)

<div align="center">
<img src="screenshots/nsfw-detector.webp" alt="NSFW Detector" width="570"/>
</div>

---

### KS Anti-Rip
> Your avatar ships scrambled, and nothing inside the bundle says how to put it back.

Needs the Kawaii Studio app (v653 or later) and a Premium, VIP or Legendary plan: the protection is
computed in the app, and this package only applies it.

- **Protected at upload.** Turn on **Protect on upload** for an avatar on the app's KS
  Anti-Rip page, then upload as you always do: the protection is applied to the build VRChat makes — the
  avatar in your scene is never changed and no copy is made. It runs *after* VRCFury and Modular Avatar
  merge, so the clothing and props they add are covered too
- Your materials and shaders are left as they are, so Poiyomi, lilToon and the Quest mobile shaders all
  keep working
- **The key is not in the bundle**: it lives only in a per-avatar `.key` in Kawaii Studio's own Keys
  folder, outside your Unity project, and the app delivers it into VRChat while you wear the avatar
- Other players see you normally — or keep the key on your PC only, and only you see the avatar whole
- **Stays under VRChat's size limit** on an avatar already near 200 MB
- PC avatars only (the key is sent on your PC); an Android build target is flagged with a one-click
  switch to Windows
- Not archived by VRChat Archive

**What it is honest about:** it is not unbreakable. With the key synced, someone in your instance with a
modified client can still read the avatar, and no client-side protection avoids that. It raises the cost
a great deal; it is not a wall.

<div align="center">
<img src="screenshots/ks-anti-rip.webp" alt="KS Anti-Rip" width="570"/>
</div>

---

### Controller To Anim
> Bake a chain of an animator controller layer's states into one safe animation clip.

- Pick an Animator Controller and one layer: the tool lists its states, their motions, speeds and transitions
- **Auto-fill from default path** builds the clip order from the layer's own transitions, or add states by hand
- Suggested durations come from each transition's exit time; the bake sample rate is yours to set
- Made for dance and motion controllers built from animation clips. It does not rebuild full controller logic (FX systems, Any State logic, Blend Trees, parameter-driven speed)
- Writes a new `.anim` under `Assets/Kawaii Studio/Animations/Controller To Anim`; the controller, the avatar and the original clips are never modified

<div align="center">
<img src="screenshots/controller-to-anim.webp" alt="Controller To Anim" width="620"/>
</div>

---

### Tail Animator to PhysBones
> Convert FImpossible Creations Tail Animator to native VRC PhysBones.

- Play Mode bone capture (position + rotation baking)
- Presets: Soft / Medium / Stiff tails
- Auto-detection of tail animators in the hierarchy
- Loop blending & PhysBone parameter tuning (Pull, Spring, Stiffness, Gravity, Immobile)

<div align="center">
<img src="screenshots/tail-to-physbones.webp" alt="Tail Animator to PhysBones" width="570"/>
</div>

---

### Exporter
> Smart .unitypackage export with dependency resolution.

- Standard export or **organized export** (sorted into Textures, Materials, Models, Audio, Animations, Shaders, Prefabs)
- Full dependency collection and validation
- Post-export folder reveal

<div align="center">
<img src="screenshots/kawaii-exporter.webp" alt="Kawaii Exporter" width="570"/>
</div>

---

### Ultimate Constraint Tool
> Copy and remap constraints between avatars — including VRC SDK variants.

- Supports ParentConstraint, PositionConstraint, RotationConstraint, ScaleConstraint, LookAtConstraint, AimConstraint
- VRC SDK variants: VRCParentConstraint, VRCRotationConstraint, etc.
- Smart bone mapping: path-based → name-based fallback

<div align="center">
<img src="screenshots/constraint-tool.webp" alt="Ultimate Constraint Tool" width="620"/>
</div>

---

### Contact Scanner
> Everything on your avatar that reacts to touch: its contact receivers and senders, with their tags. The avatar is found by itself.

- Click-to-select and focus in hierarchy
- Quick overview of all contact points

<div align="center">
<img src="screenshots/contact-scanner.webp" alt="Contact Scanner" width="560"/>
</div>

---

### Custom Shader GUIs
Every shader ships with a Kawaii Studio inspector (banner, coloured sections, community footer):
- **Vampire Eye** — Pupil smoke, sparkles, hue animation, parallax, rings (stabilised, no blinking)
- **Blood Killer** — Flow, distortion, doppelganger noise, micro waves, edge opacity
- **Hair Realistic** — Dual anisotropy, blood/liquid layer, rim light, backlight translucency; cutout build with transparency threshold, depth pre-pass, Advanced toggles
- **Screen Line** — Minimal shader with community footer
- **KSVideoDecoder** — Texture atlas video playback; the 64 atlas slots are shown only where used (the Video Animator fills them)
- **KS Screen Shader** — Screen-space video overlay (the Video Animator writes the video size into it); VR / PC placement blocks
- **VR Stereo Display** — Stereo pair debug view, mode popup (side by side, one eye, anaglyph)
- **Screen Overlay** — Distance-limited overlay used by the Video Animator's screens

---

## Security

The scans below are of earlier releases (v2.0 and v1.x). The package is plain C# source and shaders: you can read every file it installs.

### v2.0 — ✅ 0/72 Clean

| | |
|---|---|
| **SHA-256** | `1816c33d5fe32d5a97ed8aa10e514123266528f904b324d93f6ffa0da012dfe4` |
| **Detections** | **0 / 72** antivirus engines |
| **Status** | No threats detected |

[View full VirusTotal report](https://www.virustotal.com/gui/file/1816c33d5fe32d5a97ed8aa10e514123266528f904b324d93f6ffa0da012dfe4?nocache=1)

<details>
<summary>Scan details (v2.0)</summary>

| Scanner | Result |
|---------|--------|
| Kaspersky | Clean |
| McAfee | Clean |
| Avast | Clean |
| BitDefender | Clean |
| Symantec | Clean |
| Microsoft | Clean |
| ESET-NOD32 | Clean |
| Sophos | Clean |
| CrowdStrike | Clean |
| TrendMicro | Clean |
| **Total** | **0/72 detections** |

</details>

### v1.x — ✅ 0/73 Clean

| | |
|---|---|
| **SHA-256** | `9188186f829ce5ac52f2c758eeb553a8dc39b627ba53ea165e536afa558ec73e` |
| **Detections** | **0 / 73** antivirus engines |
| **Status** | No threats detected |

[View full VirusTotal report](https://www.virustotal.com/gui/file/9188186f829ce5ac52f2c758eeb553a8dc39b627ba53ea165e536afa558ec73e?nocache=1)

<details>
<summary>Scan details (v1.x)</summary>

| Scanner | Result |
|---------|--------|
| Kaspersky | Clean |
| McAfee | Clean |
| Avast | Clean |
| BitDefender | Clean |
| Norton | Clean |
| Windows Defender | Clean |
| **Total** | **0/73 detections** |

</details>

---

## Installation

### Method 1 — VRChat Creator Companion (Recommended)

[![Add to VCC](https://img.shields.io/badge/⬇%20ADD%20TO%20VCC-ONE%20CLICK-00ff41?style=for-the-badge&labelColor=1a1a2e)](https://kawaiistudio.github.io/KSUnityTools/add.html)

**Click the button** — VCC opens and adds the Kawaii Studio listing on its own. Then open
your project in VCC, find **KS Unity Tools** in the package list and hit **Add**.

Updates then show up in VCC automatically: every new release is published to the listing,
so the package just offers an **Update** button. Nothing to download by hand.

> The button can't be a raw `vcc://` link — GitHub strips those from READMEs — so it points
> at a tiny page that hands off to VCC the instant it loads. If your browser asks first,
> confirm the "Open VRChat Creator Companion" prompt.
>
> Prefer to add it by hand? In VCC → Settings → Packages → Add Repository, paste:
> `https://kawaiistudio.github.io/KSUnityTools/index.json`

### Method 2 — .unitypackage (no VCC needed)

**[➜ Download KSUnityTools.unitypackage](https://github.com/kawaiistudio/KSUnityTools/releases/latest/download/KSUnityTools.unitypackage)**

Double-click it with your project open and import. Everything installs under
`Assets/Kawaii Studio`. The VRChat-specific tools activate on their own when the VRChat
SDK is present, and stay out of the way when it isn't — so the package is safe to import
into any project.

### The workspace: `Assets/Kawaii Studio`

Whichever way you install, the package creates and maintains **`Assets/Kawaii Studio`** in
your project (`Kawaii Studio > Workspace`). The shaders and the two materials are installed
there with their published GUIDs, so you can assign, edit and export them like any asset of
yours; shaders follow package updates (the previous file is kept in `Backups~`), materials
are never replaced. Every tool writes there too: `Videos`, `Animations`, `Prefabs`, `Models`,
`KS Exported`, `Optimized`, `Protected`. Drop FFMPEG in `ThirdParty/FFMPEG` for the Video
Animator. Scripts of a pre-3.0 install found in `Assets/Kawaii Studio/Editor` are detected and
can be moved aside in one click — nothing is deleted.

### Method 3 — Unity Package Manager (git URL)
1. `Window > Package Manager` then `+` then **Add package from git URL**
2. Paste: `https://github.com/kawaiistudio/KSUnityTools.git`

---

## Usage

Every tool lives in Unity's **Kawaii Studio** menu (the VRChat ones appear when the VRChat SDK is in the project):

| Tool | Menu path |
|------|-----------|
| Studio Manager | `Kawaii Studio > Studio Manager` |
| Kawaii Studio Link | `Kawaii Studio > Kawaii Studio Link` |
| Desktop Avatar | `Kawaii Studio > Desktop Avatar` |
| Prefab Optimizer | `Kawaii Studio > Prefab Optimizer` |
| Video Animator | `Kawaii Studio > Video Animator` |
| GLB to FBX Converter | `Kawaii Studio > GLB to FBX Converter` |
| Controller To Anim | `Kawaii Studio > Universal Tools > Controller To Anim` |
| Kawaii Exporter | `Kawaii Studio > Universal Tools > Kawaii Exporter` |
| Texture Asset To PNG | `Kawaii Studio > Universal Tools > Texture Asset To PNG` (or right-click a texture) |
| Missing Script Remover | `Kawaii Studio > Universal Tools > Missing Script Remover` |
| Mesh Bone Extractor | `Kawaii Studio > Universal Tools > Mesh Bone Extractor` (or right-click an object in the Hierarchy) |
| Transform Mirror | `Kawaii Studio > Universal Tools > Transform Mirror` (or right-click an object in the Hierarchy) |
| Radial Menu Builder | `Kawaii Studio > VRC > Radial Menu Builder` (or right-click an object in the Hierarchy) |
| Skin Touch | `Kawaii Studio > VRC > Skin Touch` |
| Clothes Folds | `Kawaii Studio > VRC > Clothes Folds` |
| Clothes Slide | `Kawaii Studio > VRC > Clothes Slide` |
| IK Grab | `Kawaii Studio > VRC > IK Grab` |
| Menu Colorizer | `Kawaii Studio > VRC > Menu Colorizer` (or right-click an Expressions Menu) |
| PC to Quest Converter | `Kawaii Studio > VRC > PC to Quest Converter` |
| KS Anti-Rip | `Kawaii Studio > VRC > KS Anti-Rip` |
| NSFW Detector | `Kawaii Studio > VRC > NSFW Detector` |
| Contact Scanner | `Kawaii Studio > VRC > Contact Scanner` |
| Ultimate Constraint Tool | `Kawaii Studio > VRC > Ultimate Constraint Tool` |
| Tail to PhysBones | `Kawaii Studio > VRC > Tail to PhysBones` |
| Test in Kawaii Studio | `Kawaii Studio > Test in Kawaii Studio` (or right-click a GameObject) |
| Workspace | `Kawaii Studio > Workspace > Install or Repair / Open Folder / Scan and Repair Project` |

### Quick Start — Prefab Optimizer
1. Open `Kawaii Studio > Prefab Optimizer`
2. Drag your avatar into the **TARGET PREFAB** slot
3. Click **SCAN PREFAB**
4. Adjust texture/mesh/audio settings
5. Select/deselect individual assets
6. Click **OPTIMIZE**
7. Review the before/after stats and test in VRChat

---

## Requirements

| Component | Version |
|-----------|---------|
| Unity | **2022.3** (the VRChat version). The general tools also run on 2019.4 and newer |
| VRChat SDK | Avatars SDK 3 for the VRChat tools; **3.9 or newer** for the PC to Quest Converter |
| Kawaii Studio app | For Kawaii Studio Link, Desktop Avatar, Test in Kawaii Studio and KS Anti-Rip |
| Blender | 2.8 or newer *(GLB to FBX only)* |
| FFMPEG | Any recent version *(Video Animator only)* |
| OS | Windows (the app-linked tools); the others also on macOS and Linux |

-----------|---------|
| Unity | 2019.4+ |
| VRChat SDK | 3.0+ |
| Blender | 2.8+ *(GLB Converter only)* |
| FFMPEG | Any recent version *(Video Animator only)* |
| OS | Windows / macOS / Linux |

---

## Changelog

The current version is **3.29.1**. Every release, with what changed, is in [CHANGELOG.md](CHANGELOG.md) and on the
[Releases](https://github.com/kawaiistudio/KSUnityTools/releases) page.

---

## Contributing

- [Report bugs](https://github.com/kawaiistudio/KSUnityTools/issues)
- Suggest features via Issues
- Submit pull requests
- Star the repo if you find it useful!

---

## Credits

- **WiLLi**, developer at Kawaii Studio: Radial Menu Builder, Mesh Bone Extractor and Transform Mirror

---

## License

**MIT License** — free to use, modify, and distribute. See [LICENSE](LICENSE).

**Third-party code:** the PC to Quest Converter's engine is [VRCQuestTools](https://github.com/kurotu/VRCQuestTools)
by kurotu (MIT) with parts of [lilToon](https://github.com/lilxyzw/lilToon) by lilxyzw (MIT); their licence files ship
in `QuestConverter/Engine` (LICENSE.txt, NOTICE.txt).

---

<div align="center">

<img src="References/logo.png" alt="Kawaii Studio Logo" width="100"/>

### Made with love by **Kawaii Studio**

*Professional tools for VRChat creators*

[GitHub](https://github.com/kawaiistudio) · [Ko-fi](https://ko-fi.com/vrchatarchive) · [VRChat Group](https://vrchat.com/home/group/grp_7bf987ee-2f4a-4eae-b9b5-c060b97250ab) · [Discord](https://discord.gg/xAeJrSAgqG) · [Telegram](https://t.me/kawaiistudio)

</div>

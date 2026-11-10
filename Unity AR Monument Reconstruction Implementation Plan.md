# Unity AR Monument Reconstruction: Implementation Plan

Major project plan · Draft v2 · 10 November 2026 · v1 (1 Nov) is in git history

## What changed from v1

- **Device reality.** The only test device is a **base iPhone 16** (A18, no LiDAR). There is no Android device, so the project is now **iOS-first (ARKit)**. Android/ARCore becomes a "later, if a device turns up" item. Every tool choice below has been re-checked against "no LiDAR".
- **Two stages.** Stage A is a **barebones tabletop demo for a classroom presentation in one week (≈17 Nov 2026)**. Stage B is the long-term goal, a life-size overlay on a real ruin. Stage A is built so that Stage B reuses it as its off-site demo mode, not thrown away.
- **Fresh start.** The old `SmarakAR/` project was deleted on purpose. The lessons from it are listed in "Lessons from the v1 code".
- **Fixed ordering.** v1 started the localization spike in week 5, after modelling had begun. v2 tests localization on a rough scan *before* the big Blender investment.
- **New for Stage B:** a written site-frame spec, one swappable alignment interface, numeric go/no-go targets, a cut list, and site-selection criteria.

---

## Stage A: tabletop classroom demo (10–17 Nov 2026)

**Goal:** on the iPhone 16, detect a table, tap to place a scaled monument model, pinch, rotate and move it, and scrub a "reconstruction" slider that reveals the model layer by layer. Mirror it to the projector live, with a recorded video as a backup.

**Out of scope this week:** scanning, on-site registration, occlusion, narration, Android.

### Requirements (checked on this Mac, 10 Nov 2026)

| Need | Status | Action |
| --- | --- | --- |
| Xcode | **Have**: Xcode 27.0 on macOS 27.0.1 | Confirm it supports the iOS version on the iPhone (Day 1). |
| Unity editor | **Have**: 6000.6.7f1 | — |
| Unity **iOS Build Support** module | **Missing** (only Mac and WebGL support are installed) | Unity Hub → Installs → 6000.6.7f1 → Add modules → iOS Build Support. Start this download first; it is large. |
| Blender | **Missing** (no Blender.app found) | Install from blender.org; it's needed to open `Tajmahal_model.blend`. |
| Git LFS | **Missing** | `brew install git-lfs && git lfs install` (Homebrew is installed) |
| Free Apple ID | — | Xcode "Personal Team" signing is enough. **The free profile lasts 7 days from when it was issued**, and building again from Xcode issues a new one. |
| iPhone 16 | — | Turn on **Settings → Privacy & Security → Developer Mode**. On first launch, trust your Apple ID under Settings → General → VPN & Device Management. |
| USB-C to HDMI adapter (or AirPlay) | — | The iPhone 16 outputs video over USB-C (DisplayPort). Test it in the actual room if you can; AirPlay on campus Wi-Fi is unreliable. |

ARKit on the iPhone 16 supports everything Stage A needs: world tracking, horizontal plane detection, light estimation and people occlusion. LiDAR is not needed for tabletop AR.

### Day-by-day

**Day 1 (Tue 10 Nov): toolchain gate.** This is the most important day.
0. Check compatibility before anything else: Unity 6000.6's supported Xcode version (Unity release notes) against your Xcode 27, and your Xcode against the iPhone's iOS version (Settings → General → About). A mismatch here is the most likely Day 1 blocker. If Unity doesn't support Xcode 27 yet, install the newest Unity 6 release from Hub that does.
1. Create a new project from Unity Hub's **AR Mobile** template (Unity 6, URP). It ships with AR Foundation, the XR Interaction Toolkit, an AR Session plus XR Origin (Mobile AR), and a sample scene that spawns objects on tapped planes. Starting from it replaces about 400 lines of hand-written placement code. Check exactly which move, rotate and scale gestures the sample includes, since component names differ between template versions.
2. Immediately set **Player Settings → Bundle Identifier** to something unique (e.g. `com.<yourname>.smarak`). The template default will clash with signing.
3. Make sure the iOS **Camera Usage Description** is filled in. ARKit apps crash on launch without it.
4. Build to Xcode, sign with your Personal Team and run on the iPhone **with the template unchanged**.
5. **Gate:** if the template is not running on the phone by the end of Day 2, switch the primary demo to the AR Quick Look fallback below and keep fixing Unity in parallel.

**Day 2 (Wed): prepare the model in Blender** (`3d assets/Tajmahal_model.blend`)
1. The source model has **≈1.22 M triangles** and a 95 MB OBJ. Decimate it to **≤ 300 k triangles** (aim for 150–200 k). The A18 can draw more, but this keeps thermals, import time and file size sane.
2. Apply scale so that **1 Blender unit = 1 m at real size** (the Taj is ≈ 73 m to the finial). Put the origin at the **centre of the plinth base**, with the model standing on Z = 0.
3. **Rename and parent the parts into explicit groups:** `Base`, `Walls`, `Domes`, `Minarets` (plus `Details` if useful). The old code guessed groups from Blender primitive names like `circle.009`, which breaks the moment the mesh changes.
4. **Materials:** the model's `.mtl` references **no texture maps**, only 7 flat-colour materials, so `gddddddddd.png` and the old carpet texture aren't actually used. In Unity, assign URP Lit materials (white marble, red sandstone base). A UV-mapped marble texture is optional polish, not a requirement.
5. Export **FBX** for Unity. For the Quick Look fallback, make a separate copy decimated to **≤ 100 k triangles** and export it as USDZ (File → Export → Universal Scene Description, `.usdz`). If it looks wrong on the phone, export GLB instead and convert it in Apple's **Reality Converter**. AirDrop the file to the iPhone and open it once to test.
6. **Find out where the model came from and what its licence is.** It is a downloaded asset from 2020. Credit it on a slide and in the app's About screen. If you cannot confirm the licence, say "third-party placeholder model" in the presentation.

**Day 3 (Thu): put the monument in the app**
1. Import the model. Make a `Monument` prefab with the groups as children and a root scale of **1:150** (≈ 0.5 m tall on a table), adjustable between 1:400 and 1:75.
2. Swap the template's placed object for this prefab.
3. Add a `MonumentLayers` script: a slider (0–1) that switches groups on in order (Base → Walls → Domes → Minarets). Look up groups by their explicit names, not by guessing.

**Day 4 (Fri): UI**
- Instruction text that changes with state ("Move phone to find a table" → "Tap to place" → "Pinch / twist / drag").
- A reconstruction slider, a Reset button, a Hide-planes toggle, and a small "Interpretation, not a survey-accurate model" label.

**Day 5 (Sat): polish and test in classroom conditions**
- Use ARKit light estimation for the main light and add a transparent shadow-catcher plane under the model. Grounding shadows make tabletop AR look convincing.
- **Plane detection fails on plain white or glossy tables.** Bring a textured mat, poster or newspaper to put under the phone's view. This is the most common reason a classroom AR demo dies.
- Run a 10-minute stress test: check that the phone doesn't get hot and the frame rate stays stable.

**Day 6 (Sun): backups and rehearsal**
- Screen-record a clean 60–90 s run on the iPhone (Control Centre → Screen Recording). This is the backup if live AR fails.
- **Build and run again from Xcode** so the free provisioning profile gets reissued. Then check the profile's expiry date in Xcode (target → Signing & Capabilities), and make sure it falls after the presentation.
- Rehearse with the actual projector setup.

**Day 7 (Mon 16 Nov): buffer.** No new features.

### Fallbacks, in order

1. Live Unity app, mirrored over USB-C to HDMI.
2. **AR Quick Look:** AirDrop the USDZ to the iPhone and open it in Files. You get tabletop AR with placement, scaling and shadows, with no app and no signing. Prepare it on Day 2; it takes 10 minutes.
3. The recorded video.

### Lessons from the v1 code (don't repeat them)

- **Input mismatch.** The old project set *Active Input Handling* to the new Input System only (`activeInputHandler: 1`), but the scripts used legacy `UnityEngine.Input.GetTouch`, which throws on device in that mode. Use the template's XRI/Input System interactions, or `EnhancedTouch` if you write touch code yourself.
- **The bundle ID was still the Unity template default.**
- The **reconstruction slider simply toggled Blender primitive groups** (see Day 2.3).
- **A 95 MB OBJ was committed to plain git** with no remote, and it stays in the history. Chosen path: **keep this repo**. Commit the deletion of `SmarakAR/` as "start fresh", then run `git lfs install` and `git lfs track "*.fbx" "*.obj" "*.blend" "*.stl" "*.png" "*.usdz"` before adding the new project. The 95 MB blob is under GitHub's 100 MB hard limit, so pushing works, with a size warning. **Don't add `3d assets/` to git** (the `.blend` is 75 MB, the STL 37 MB). Keep the raw sources there as local or cloud backup, and commit only the decimated FBX inside the Unity project. Add a private GitHub remote so the Mac isn't the only copy.

### Stage A definition of done

- [ ] The app runs on the iPhone 16, signed and installed within the last 7 days
- [ ] Place, scale, rotate and move work on a textured table
- [ ] The reconstruction slider reveals 4 named groups
- [ ] Shadow under the model, stable framerate for 10 min
- [ ] Projector mirroring tested; USDZ and recorded video ready
- [ ] Model source and licence credited

---

## Stage B: on-site ruin reconstruction (after the presentation)

The core idea from v1 still holds: **scan the ruin once and author everything in the scan's coordinate frame**, so alignment comes almost free once the phone recognises the site. What changes is the device constraint: one non-LiDAR iPhone.

### B0. Decisions (within 1 week of restarting)

**Pick the site against these criteria:**
1. **Actually ruined or unfinished.** There must be something to reconstruct. The Taj Mahal is intact, so it is fine as the tabletop demo but not as the on-site target.
2. **Revisitable.** You will need several visits for capture, a localization spike and field tests. Prefer a site within a day trip.
3. **Photography permitted, and tripods if needed.** Check the ASI or site rules in writing. **Assume drones are not allowed**; most protected sites, and Delhi NCR in general, are restricted airspace.
4. **References exist:** plans, reports, old drawings, or surviving comparable structures.
5. **Small enough to capture well:** roughly 5–40 m, where you can walk all the way round.

Unfinished or partly ruined structures in the Delhi area fit this well (an ASI-protected ruin in Mehrauli, Tughlaqabad, or the unfinished Alai Minar at the Qutub complex, for example). Verify the current photography rules for whichever you shortlist.

Also confirm the final deadline and the Stage B demo location. If the evaluator won't be at the site, Stage A's tabletop mode, using the *site* model, is the final demo, and on-site results are presented as recorded evidence.

### B1. Rough capture and localization spike (2 weeks), *before* heavy modelling

1. Do a rough photogrammetry pass with the iPhone camera: 150–300 photos, overcast light, locked exposure if possible. Process it in RealityCapture, Metashape or Meshroom, or use the photo mode in Polycam or Scaniverse. **LiDAR modes aren't available**, so photo-based capture is the path.
2. Tape-measure 3–5 distances for scale ground truth.
3. Spike two localization candidates on site, on the iPhone, using the rough scan:
   - **Image marker** (printed or laminated sign at a surveyed spot; AR Foundation image tracking). This is the most reliable baseline.
   - **One markerless option** that runs on a non-LiDAR iPhone: ARCore **Geospatial** via ARCore Extensions for iOS (needs Google Street View/VPS coverage at the site, plus a Google Cloud API key and internet), or **Immersal**/**MultiSet** VPS built from your photo scan.
   - **Drop Vuforia Area Targets.** Creating them needs a LiDAR device or a professional scanner. Vuforia Model Targets are possible but replace AR Foundation's session stack, which is a big architectural fork; take that route only if both spike options fail.
   - **Niantic NSDK/VPS2:** tooling is still in flux (see v1 notes). Re-check before considering it.
4. **Go/no-go:** pick the method with the lowest measured error and time-to-lock. Manual alignment is always built (B4).

> Tooling availability, pricing and device support change often. Re-verify every SDK above against its current docs at the start of B1. The v1 links are kept at the bottom.

### B2. Site-frame spec (write this before modelling, 1–2 pages)

This is the contract that makes "author against the scan" actually work:
- **Origin:** a physical, re-findable point on the ruin (e.g. the NE corner of the plinth at ground level), photographed and described.
- **Axes:** +Y up; +Z toward a named landmark or true north. Record which one.
- **Units:** metres, scale verified against the tape measurements (error ≤ 1 %).
- **Marker pose:** the image marker's position and orientation *in site coordinates*, measured on site.
- **Blender → Unity conversion:** Blender is Z-up, Unity is Y-up. Fix the FBX export axis settings once, and test them with a 1 m axis-gizmo object that must come out exactly right in Unity.
- **Mesh naming:** `Existing`, `Reconstructed_<era>`, `Details`, `Occluder`.

### B3. Asset pipeline (3–4 weeks)

As in v1 Phase 3, using the spec in B2: clean the scan, rebuild the missing parts from references, and split into the named meshes. Budget **≤ 300 k visible triangles**, 2K–4K atlases, baked AO, LODs. Have a faculty or archaeology contact review the model, and label it an **interpretation**.

### B4. AR experience (3 weeks)

- **One alignment interface.** Manual, marker and VPS all produce a single `SiteRoot` pose, so the content never cares where its pose came from. Smooth pose updates instead of snapping, and handle tracking loss and relocalization. Save manual nudges as a per-site preset.
- **Modes:** *On-site* (life-size, `SiteRoot` from alignment) and *Tabletop* (the same site model at 1:50–1:200, placed on a plane). Tabletop is the Stage A code with the new model.
- Reveal effects: era slider, dissolve or fade shader, before/after.
- **Occlusion (only if the alignment targets below are met):** use the `Existing`/`Occluder` mesh as a depth-only mask. **People occlusion** works on the iPhone 16 through ARKit human segmentation. **Environment depth occlusion does not** (it needs LiDAR); don't plan for it.
- Lighting: light estimation, a sun-matched directional light, and a shadow catcher.
- Content: hotspots, optional narration.

### B5. App shell and UX (1 week, overlaps B4)

Onboarding and permissions (camera; location if using Geospatial), a "stand here" guide with a reference photo, a tracking-lost screen, and offline asset bundling. Add a safety note: users walk backwards while looking at a phone on uneven ground.

### B6. Field testing (2 weeks)

**Set the targets before you test.** Express error as on-screen deviation at a typical viewing distance, since that is what users actually see:

| Metric | Target | Fail → action |
| --- | --- | --- |
| Landmark overlay error (5–10 marked points, at 10–20 m) | ≤ 20 cm / ≤ 1° | > 50 cm: no occlusion; market it as a "ghost overlay" |
| Drift after a 30 m walk | ≤ 30 cm | Re-scan the marker, or add more markers |
| Time to lock | ≤ 10 s | Improve the guidance UI |
| Frame rate | ≥ 30 fps sustained for 10 min | Cut triangles and LODs |

For a sense of scale: a 2° heading error at 20 m puts the model ≈ 70 cm off.

Test at different times of day and in different weather. **Capture evidence on every visit:** screen recordings, photos of the landmark points, and logged poses. Also check whether your toolchain can record and replay AR sessions on iOS (it is unverified for AR Foundation on iOS). If it can, you could tune alignment at home without making a new trip. Optionally run a SUS study with 10–20 users.

### B7. Delivery

The build plus a recorded on-site demo video, documentation, evaluation (the B6 tables), and future work.

### Cut list (drop in this order if late)

Narration → era variants beyond two → people occlusion → markerless VPS (keep marker + manual) → on-site mode entirely (tabletop with the site model, plus recorded field evidence).

### Top risks

| Risk | Mitigation |
| --- | --- |
| Single, non-LiDAR test device | Plan only around ARKit features available without LiDAR; borrow a second iPhone for B6 if possible |
| Free signing expires every 7 days, max 3 apps | Reinstall before every site visit and demo; consider the paid Apple Developer Program if you need TestFlight for a user study |
| Localization fails in changing light or vegetation | Marker and manual fallbacks are always built |
| Poor photogrammetry (sky, shiny stone, crowds) | Overcast light, more photos, masking, early-morning visits |
| Site rules (photography, tripod, drone) | Get written permission in B0 |
| Model licence | Credit or replace downloaded assets; the Stage B model is your own |
| Scope creep | One site, one polished experience, the cut list above |

## Tooling notes

Carried from v1 (checked 1 Nov 2026). Re-verify before Stage B.

- ARCore, Unity 6 and AR Foundation 6: https://developers.google.com/ar/whatsnew-arcore
- Unity Personal revenue threshold: https://unity.com/products/pricing-updates
- Vuforia Basic plan limits: https://developer.vuforia.com/library/faqs/pricing-and-licensing-options
- Niantic NSDK 4.0 migration: https://www.nianticspatial.com/docs/nsdk/migration_guide
- Lightship.dev decommissioning: https://private.nianticspatial.com/docs/nsdk/3.17.0/

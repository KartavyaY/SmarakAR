# Unity AR Monument Reconstruction: Implementation Plan

Major project plan · Draft v1 · 1 November 2026

The hard part of this project isn’t Unity or the 3D model. It’s **registration**: making the reconstruction lock onto the real ruin at the right position, scale and orientation, and stay there as the phone moves. This plan is built around one idea: scan the ruin once and reuse that scan for everything.

## The core pipeline

1. Scan the ruin with photogrammetry.
2. Build the “full glory” model on top of that scan in Blender, so both share one coordinate space.
3. Use the scan (or a derivative) to let the phone recognize the monument.
4. Unity spawns the reconstruction at the recognized pose. Alignment comes almost for free, because the model was authored against the scan.

## Phase 0: Decisions (week 1)

- **One monument.** Pick a single site you can visit repeatedly, and check photography and drone permissions, since many protected sites restrict them.
- **Platform.** Android-first (ARCore) is the easiest to test. AR Foundation lets you add iOS later.
- **Localization method.** See Phase 4.

## Phase 1: Toolchain and AR “hello world” (weeks 1–2)

- Use Unity 6 LTS, AR Foundation 6.x, the ARCore XR plugin (and ARKit if you go iOS), and the URP mobile template.
- ARCore fully supports Unity 6 and AR Foundation 6, and Unity Personal is free for projects under $200K in revenue and funding, so a student project is covered.
- **Goal:** build to your phone, detect a plane, place a cube.

## Phase 2: Capture the monument (weeks 2–4)

- Take 200–500+ overlapping photos at multiple heights in even, overcast light with consistent exposure. A drone helps if allowed, and a LiDAR phone scan (Scaniverse or Polycam) is a quick backup.
- Take a few tape-measured distances for ground-truth scale.
- Gather references for the reconstruction: site plans, archaeological reports, old drawings, and comparable surviving monuments.

## Phase 3: 3D asset pipeline (weeks 3–8, the biggest chunk)

1. **Photos to mesh:** RealityCapture, Metashape, Meshroom (free) or Polycam.
2. **Clean up in Blender:** fix the scale (1 unit = 1 m), set the origin at a sensible anchor point, and remove noise.
3. **Reconstruct:** keep the surviving geometry and rebuild missing parts from your references. Split the result into separate meshes (*Existing*, *Reconstructed*, *Details*) so you can toggle them in the app.
4. **Optimize for mobile:** aim for roughly 100–300k visible triangles, 2K–4K texture atlases, baked lighting and AO, and LODs. Export as FBX or glTF.
5. **Validate:** have a faculty advisor or history/archaeology contact review the model. This adds credibility, and the model should be labelled as an “interpretation”.

## Phase 4: Localization (weeks 5–9, make or break)

Your options:

- **Vuforia Model/Area Targets** use your scan as the thing the phone recognizes. The free Basic plan lets you develop with them but not publish to an app store, which is fine for a sideloaded demo. They are sensitive to lighting and vegetation changes.
- **ARCore Geospatial API** needs no scan and anchors by location using Street View data. It suits large outdoor monuments with coverage, but accuracy is only roughly decimeters to meters, and it needs internet. ARCore Extensions includes Geospatial samples for AR Foundation 6. Check whether your site has coverage first.
- **Niantic NSDK VPS2** uses your own scan to create a localizable map. The tooling is in flux: ARDK 3.x/Lightship has been replaced by NSDK 4.0 with VPS2, and lightship.dev was decommissioned on 27 February 2026, with projects moved to the Scaniverse portal. Verify the current onboarding steps before committing.
- **Immersal or MultiSet** are alternative scan-based visual positioning services with free tiers (limits apply).
- **Image marker** (a plaque or printed sign at a fixed spot) is the most reliable option. Scan it once to initialize alignment, then let SLAM take over. It isn’t “just point at the monument”, but it is a great fallback.
- **Manual alignment** lets the user place, rotate and nudge the model with sliders, and saves per-site presets. **Build this regardless.** It guarantees a working demo.

**Recommendation:** run a 1-week spike on two candidates (Vuforia Model/Area Target, plus Geospatial if the site has coverage), pick the winner, and keep marker and manual alignment as fallbacks.

## Phase 5: The AR experience (weeks 8–11)

- **Stable placement:** smooth the pose rather than snapping it, and handle tracking loss and relocalization gracefully.
- **Reveal effects:** a before/after slider, a dissolve or fade shader, and an era toggle (ruin, partial, full).
- **Occlusion:** use the *Existing* mesh as a depth-only mask so the real ruin sits correctly inside the model. Add depth-based occlusion for people walking in front, which is device-dependent.
- **Lighting:** AR Foundation light estimation, a sun-matched directional light, and a shadow catcher on the ground.
- **Content:** info hotspots, audio narration and an optional second language.
- **Performance:** target 30 fps and watch thermals.

## Phase 6: App shell and UX (weeks 9–11)

Onboarding (camera and location permissions), a “stand here” guide with a reference photo, scanning-guidance UI, a tracking-lost recovery screen, and offline asset bundling.

## Phase 7: Field testing (weeks 10–13)

- Test at different times of day and in different weather, on at least 3 devices.
- **Measure alignment error:** mark 5–10 landmark points on the ruin and record the overlay deviation in cm and degrees. Also track drift while walking, time-to-lock, FPS and battery.
- Optionally run a small user study (10–20 people) with a SUS questionnaire. Numbers like these make the report much stronger.

## Phase 8: Delivery (weeks 13–14)

Build the APK, record a backup demo video (live AR can fail on demo day), and write up the documentation, evaluation and future work.

## Build order: thin vertical slice first

1. **MVP:** one monument, Android, a rough scan, manual or marker alignment, the overlay, and a before/after slider. This proves the whole loop end-to-end early.
2. **Target:** markerless auto-localization with accurate alignment and occlusion.
3. **Stretch:** multiple eras, narration, iOS, and more monuments.

## Top risks

- **Localization fails in changing light:** keep the marker and manual fallbacks.
- **Poor photogrammetry** from shiny surfaces, sky, vegetation or moving people: shoot more, mask, and re-capture.
- **Mobile performance:** enforce poly budgets early and test on a mid-range phone.
- **Scope creep:** one monument, one polished experience.

## Assumptions and open questions

This plan assumes a \~14-week timeline and Android as the primary platform. To tighten the schedule and choose the localization method, still to confirm:

- Which monument, and whether it is indoor or outdoor
- The project deadline
- Android or iOS

## Tooling notes (checked November 2026)

- ARCore, Unity 6 and AR Foundation 6: https://developers.google.com/ar/whatsnew-arcore
- Unity Personal revenue threshold: https://unity.com/products/pricing-updates
- Vuforia Basic plan limits: https://developer.vuforia.com/library/faqs/pricing-and-licensing-options
- Niantic NSDK 4.0 migration: https://www.nianticspatial.com/docs/nsdk/migration\_guide
- Lightship.dev decommissioning: https://private.nianticspatial.com/docs/nsdk/3.17.0/

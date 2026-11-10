"""Smarak - headless Blender pipeline for the Taj Mahal model (Stage A, Day 2).

Two stages, so the manual grouping step (Base / Walls / Domes / Minarets) can sit
in between:

  prep    source .blend -> prepped .blend
          bake all modifiers, drop lights/cameras/curves/empties, apply transforms,
          decimate to a triangle budget, scale to real size (1 unit = 1 m),
          origin at the centre of the base with the model standing on Z = 0.
          The source file is never modified.

  export  prepped (or hand-grouped) .blend -> FBX for Unity + USDZ for AR Quick Look
          FBX: real size, Y-up for Unity, keeps object names and parent empties.
          USDZ: further decimated copy at tabletop scale (default 1:150).
          The .blend is not saved, so the USDZ decimation never touches it.

prep refuses to overwrite an existing --out (pass --force): it strips empties,
so it must never be pointed at a hand-grouped file. Do the grouping in a copy
saved as Tajmahal_grouped.blend; export can be re-run after every change.

Usage (from the Smarak folder):

  blender -b "3d assets/Tajmahal_model.blend" --python tools/blender/taj_pipeline.py -- \
      prep --out "3d assets/Tajmahal_prepped.blend"

  # ...open prepped, group by hand, File > Save As "Tajmahal_grouped.blend"...

  blender -b "3d assets/Tajmahal_grouped.blend" --python tools/blender/taj_pipeline.py -- \
      export --fbx SmarakAR/Assets/Models/Taj/Tajmahal.fbx \
             --usdz "3d assets/export/Tajmahal_quicklook.usdz"

Options: prep --tris 200000 --height 73
         export --usdz-tris 100000 --usdz-scale 150
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector


# ---------------------------------------------------------------- helpers

def log(*a):
    print("[taj]", *a, flush=True)


def mesh_objects():
    return [o for o in bpy.data.objects if o.type == 'MESH']


def tri_count(mesh):
    return sum(len(p.vertices) - 2 for p in mesh.polygons)


def total_tris():
    return sum(tri_count(o.data) for o in mesh_objects())


def world_bbox(objs):
    lo = Vector((math.inf,) * 3)
    hi = Vector((-math.inf,) * 3)
    for o in objs:
        mw = o.matrix_world
        for v in o.data.vertices:
            w = mw @ v.co
            lo = Vector(map(min, lo, w))
            hi = Vector(map(max, hi, w))
    return lo, hi


def world_area(o):
    """Surface area in world units (approximate under non-uniform scale)."""
    det = abs(o.matrix_world.to_3x3().determinant())
    return sum(p.area for p in o.data.polygons) * (det ** (2.0 / 3.0))


def bake_modifiers(objs):
    """Replace each object's mesh with its evaluated mesh, then clear modifiers.

    All evaluated meshes are captured before any modifier is cleared, because
    mirror / geometry-nodes modifiers can reference other objects.
    """
    dg = bpy.context.evaluated_depsgraph_get()
    baked = {}
    for o in objs:
        if o.modifiers:
            baked[o.name] = bpy.data.meshes.new_from_object(
                o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    for o in objs:
        if o.name in baked:
            old = o.data
            o.modifiers.clear()
            o.data = baked[o.name]
            o.data.name = old.name
            if old.users == 0:
                bpy.data.meshes.remove(old)
        elif o.data.users > 1:
            o.data = o.data.copy()  # make single-user before transforming data
    return len(baked)


def decimate_to(target, objs, floor=300, passes=4):
    """Decimate meshes so the total is <= target.

    Budget is shared by surface area: every object gets the same triangle
    density (tris per m^2), capped at its current count and floored so small
    parts survive. Dense parts (thin rings, subdivided trims) lose the most.
    Repeats because collapse decimation doesn't hit its ratio exactly.
    """
    goal = target
    for p in range(passes):
        counts = {o.name: tri_count(o.data) for o in objs}
        total = sum(counts.values())
        if total <= target:
            log(f"decimate: {total:,} tris <= {target:,}, done after {p} pass(es)")
            return total
        areas = {o.name: max(world_area(o), 1e-9) for o in objs}

        def budget(d):
            return sum(min(counts[n], max(floor, areas[n] * d)) for n in counts)

        lo, hi = 0.0, max(counts[n] / areas[n] for n in counts)
        for _ in range(60):  # bisection on density
            mid = (lo + hi) / 2
            if budget(mid) > goal:
                hi = mid
            else:
                lo = mid
        dens = lo
        for o in objs:
            n = counts[o.name]
            allow = min(n, max(floor, areas[o.name] * dens))
            ratio = allow / n if n else 1.0
            if ratio < 0.999:
                m = o.modifiers.new("taj_decimate", 'DECIMATE')
                m.decimate_type = 'COLLAPSE'
                m.ratio = ratio
                m.use_collapse_triangulate = True
        bake_modifiers(objs)
        after = total_tris()
        log(f"decimate pass {p + 1}: {total:,} -> {after:,} (goal {goal:,})")
        if after > target:
            goal = int(goal * target / after * 0.98)
    return total_tris()


def apply_transforms(objs):
    """Bake world transforms into mesh data; objects end at identity."""
    mats = {o.name: o.matrix_world.copy() for o in objs}
    for o in objs:
        mw = mats[o.name]
        o.parent = None
        o.data.transform(mw)
        if mw.to_3x3().determinant() < 0:
            o.data.flip_normals()  # negative scale reverses winding
        o.matrix_world = Matrix.Identity(4)


# ---------------------------------------------------------------- stages

def stage_prep(args):
    src = bpy.data.filepath
    out = os.path.abspath(args.out)
    if os.path.abspath(src) == out:
        sys.exit("prep: --out must differ from the source file")
    if os.path.exists(out) and not args.force:
        # prep strips all empties, so overwriting a hand-grouped file would
        # silently destroy the grouping.
        sys.exit(f"prep: {out} exists; pass --force to overwrite it")

    objs = mesh_objects()
    log(f"source: {src}")
    log(f"meshes: {len(objs)}, tris before bake: {total_tris():,}")

    n = bake_modifiers(objs)
    log(f"baked modifiers on {n} objects, tris now: {total_tris():,}")

    # Drop everything that isn't a mesh (lights, camera, curve, helper empties)
    # only after baking, since modifiers referenced some of them.
    dropped = [o.name for o in bpy.data.objects if o.type != 'MESH']
    apply_transforms(objs)
    for name in dropped:
        bpy.data.objects.remove(bpy.data.objects[name], do_unlink=True)
    log(f"removed non-mesh objects: {dropped}")

    decimate_to(args.tris, objs)

    lo, hi = world_bbox(objs)
    height = hi.z - lo.z
    s = args.height / height
    centre = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    m = Matrix.Scale(s, 4) @ Matrix.Translation(-centre)
    for o in objs:
        o.data.transform(m)
    log(f"scale x{s:.4f} (height {height:.3f} -> {args.height} m), "
        f"origin moved from {tuple(round(c, 3) for c in centre)}")

    sc = bpy.context.scene
    sc.unit_settings.system = 'METRIC'
    sc.unit_settings.scale_length = 1.0

    lo, hi = world_bbox(objs)
    log(f"result: {total_tris():,} tris, bbox min {tuple(round(c, 2) for c in lo)} "
        f"max {tuple(round(c, 2) for c in hi)}")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out, copy=False)
    log(f"saved {out}")


def stage_export(args):
    objs = mesh_objects()
    log(f"input: {bpy.data.filepath}, {len(objs)} meshes, {total_tris():,} tris")
    groups = [o.name for o in bpy.data.objects if o.type == 'EMPTY']
    log(f"group empties: {groups or 'none yet (ungrouped export)'}")

    if args.fbx:
        fbx = os.path.abspath(args.fbx)
        os.makedirs(os.path.dirname(fbx), exist_ok=True)
        bpy.ops.export_scene.fbx(
            filepath=fbx,
            use_selection=False,
            object_types={'MESH', 'EMPTY'},
            apply_unit_scale=True,
            apply_scale_options='FBX_SCALE_ALL',
            axis_forward='-Z',
            axis_up='Y',
            bake_space_transform=True,
            use_mesh_modifiers=True,
            mesh_smooth_type='FACE',
            add_leaf_bones=False,
            bake_anim=False,
            path_mode='AUTO',
        )
        log(f"FBX -> {fbx} ({os.path.getsize(fbx) / 1e6:.1f} MB)")

    if args.usdz:
        decimate_to(args.usdz_tris, objs)
        root = bpy.data.objects.new("Tajmahal", None)
        bpy.context.scene.collection.objects.link(root)
        for o in list(bpy.data.objects):
            if o is not root and o.parent is None:
                o.parent = root
        root.scale = (1.0 / args.usdz_scale,) * 3
        usdz = os.path.abspath(args.usdz)
        os.makedirs(os.path.dirname(usdz), exist_ok=True)
        bpy.ops.wm.usd_export(
            filepath=usdz,
            selected_objects_only=False,
            export_materials=True,
            generate_preview_surface=True,
            export_lights=False,
            export_cameras=False,
            triangulate_meshes=True,
            convert_orientation=True,
            export_global_forward_selection='NEGATIVE_Z',
            export_global_up_selection='Y',
        )
        log(f"USDZ -> {usdz} ({os.path.getsize(usdz) / 1e6:.1f} MB), "
            f"1:{args.usdz_scale:g} = {73 / args.usdz_scale:.2f} m tall")
    # deliberately not saving: the USDZ decimation must not reach the .blend


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="taj_pipeline.py")
    sub = ap.add_subparsers(dest="stage", required=True)
    p = sub.add_parser("prep")
    p.add_argument("--out", required=True)
    p.add_argument("--tris", type=int, default=200_000)
    p.add_argument("--height", type=float, default=73.0)
    p.add_argument("--force", action="store_true",
                   help="overwrite --out if it exists")
    e = sub.add_parser("export")
    e.add_argument("--fbx")
    e.add_argument("--usdz")
    e.add_argument("--usdz-tris", type=int, default=100_000)
    e.add_argument("--usdz-scale", type=float, default=150.0)
    args = ap.parse_args(argv)
    if args.stage == "export" and not (args.fbx or args.usdz):
        ap.error("export needs --fbx and/or --usdz")
    {"prep": stage_prep, "export": stage_export}[args.stage](args)


main()

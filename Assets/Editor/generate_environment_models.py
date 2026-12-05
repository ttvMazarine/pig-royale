import math
import os
import struct
import zlib

def write_obj(filepath, parts):
    os.makedirs(os.path.dirname(filepath), exist_ok=True)
    with open(filepath, 'w') as f:
        f.write('# Pig Royale 3D Low-Poly Model\n')
        v_offset = 1
        for part_name, mat_name, verts, faces in parts:
            f.write(f'g {part_name}\n')
            f.write(f'usemtl {mat_name}\n')
            for v in verts:
                f.write(f'v {v[0]:.4f} {v[1]:.4f} {v[2]:.4f}\n')
            for face in faces:
                idx_str = ' '.join(str(i + v_offset) for i in face)
                f.write(f'f {idx_str}\n')
            v_offset += len(verts)

def make_cylinder(base_y, top_y, r_base, r_top, segments=8, offset_x=0, offset_z=0):
    verts = []
    faces = []
    for i in range(segments):
        a = 2.0 * math.pi * i / segments
        verts.append((offset_x + r_base * math.cos(a), base_y, offset_z + r_base * math.sin(a)))
    for i in range(segments):
        a = 2.0 * math.pi * i / segments
        verts.append((offset_x + r_top * math.cos(a), top_y, offset_z + r_top * math.sin(a)))
    for i in range(segments):
        n = (i + 1) % segments
        faces.append([i, n, n + segments, i + segments])
    b_center = len(verts)
    verts.append((offset_x, base_y, offset_z))
    for i in range(segments):
        n = (i + 1) % segments
        faces.append([b_center, n, i])
    t_center = len(verts)
    verts.append((offset_x, top_y, offset_z))
    for i in range(segments):
        n = (i + 1) % segments
        faces.append([t_center, i + segments, n + segments])
    return verts, faces

def make_box(center, size):
    cx, cy, cz = center
    sx, sy, sz = size[0]*0.5, size[1]*0.5, size[2]*0.5
    verts = [
        (cx - sx, cy - sy, cz - sz),
        (cx + sx, cy - sy, cz - sz),
        (cx + sx, cy + sy, cz - sz),
        (cx - sx, cy + sy, cz - sz),
        (cx - sx, cy - sy, cz + sz),
        (cx + sx, cy - sy, cz + sz),
        (cx + sx, cy + sy, cz + sz),
        (cx - sx, cy + sy, cz + sz),
    ]
    faces = [
        [0, 1, 2, 3],
        [5, 4, 7, 6],
        [4, 0, 3, 7],
        [1, 5, 6, 2],
        [3, 2, 6, 7],
        [4, 5, 1, 0]
    ]
    return verts, faces

def combine_meshes(mesh_list):
    all_v = []
    all_f = []
    v_off = 0
    for v, f in mesh_list:
        all_v.extend(v)
        for face in f:
            all_f.append([idx + v_off for idx in face])
        v_off += len(v)
    return all_v, all_f

def make_cone(base_y, tip_y, radius, segments=8, rot=0.0):
    verts = []
    faces = []
    for i in range(segments):
        a = 2.0 * math.pi * i / segments + rot
        verts.append((radius * math.cos(a), base_y, radius * math.sin(a)))
    tip_idx = len(verts)
    verts.append((0, tip_y, 0))
    base_center = len(verts)
    verts.append((0, base_y, 0))

    for i in range(segments):
        n = (i + 1) % segments
        faces.append([i, n, tip_idx])
        faces.append([base_center, n, i])
    return verts, faces

def make_icosphere(center, radius, jitter=0.15):
    cx, cy, cz = center
    t = (1.0 + math.sqrt(5.0)) / 2.0
    raw_v = [
        (-1,  t,  0), ( 1,  t,  0), (-1, -t,  0), ( 1, -t,  0),
        ( 0, -1,  t), ( 0,  1,  t), ( 0, -1, -t), ( 0,  1, -t),
        ( t,  0, -1), ( t,  0,  1), (-t,  0, -1), (-t,  0,  1)
    ]
    import random
    random.seed(int(center[0]*100 + center[1]*10 + center[2]))
    verts = []
    for x, y, z in raw_v:
        d = math.sqrt(x*x + y*y + z*z)
        j = 1.0 + (random.random() - 0.5) * jitter
        verts.append((cx + (x/d)*radius*j, cy + (y/d)*radius*j, cz + (z/d)*radius*j))
    
    faces = [
        [0, 11, 5], [0, 5, 1], [0, 1, 7], [0, 7, 10], [0, 10, 11],
        [1, 5, 9], [5, 11, 4], [11, 10, 2], [10, 7, 6], [7, 1, 8],
        [3, 9, 4], [3, 4, 2], [3, 2, 6], [3, 6, 8], [3, 8, 9],
        [4, 9, 5], [2, 4, 11], [6, 2, 10], [8, 6, 7], [9, 8, 1]
    ]
    return verts, faces

def make_curved_blade(base_x, base_z, yaw_deg, height, width, bend_dist, thickness=0.04):
    """Creates a 3-segment curved, tapered 3D grass blade with triangular tip."""
    yaw = math.radians(yaw_deg)
    dir_x = math.cos(yaw)
    dir_z = math.sin(yaw)
    perp_x = -dir_z
    perp_z = dir_x

    # 3 cross-sections (base, mid, upper) + 1 sharp tip vertex
    levels = [
        (0.0, width * 0.50, 0.0),
        (height * 0.42, width * 0.38, bend_dist * 0.30),
        (height * 0.76, width * 0.22, bend_dist * 0.68),
    ]
    verts = []
    for y, half_w, fwd in levels:
        cx = base_x + dir_x * fwd
        cz = base_z + dir_z * fwd
        # 3 vertices per cross-section (left edge, right edge, back ridge) for crisp 3D volume
        verts.append((cx + perp_x * half_w, y, cz + perp_z * half_w))
        verts.append((cx - perp_x * half_w, y, cz - perp_z * half_w))
        verts.append((cx - dir_x * thickness, y, cz - dir_z * thickness))

    # Tip vertex (index 9)
    tip_x = base_x + dir_x * bend_dist
    tip_z = base_z + dir_z * bend_dist
    verts.append((tip_x, height, tip_z))

    # Lower faces (between level 0 and level 1)
    base_faces = [
        [0, 1, 4, 3],
        [1, 2, 5, 4],
        [2, 0, 3, 5],
    ]
    # Upper & tip faces (between level 1, level 2, and tip 9)
    tip_faces = [
        [3, 4, 7, 6],
        [4, 5, 8, 7],
        [5, 3, 6, 8],
        [6, 7, 9],
        [7, 8, 9],
        [8, 6, 9],
    ]
    return verts, base_faces, tip_faces

# 1. PINE TREE
def build_pine_tree():
    trunk_v, trunk_f = make_cylinder(0, 5.0, 0.45, 0.28, segments=8)
    cone1_v, cone1_f = make_cone(2.8, 6.0, 2.4, segments=8, rot=0)
    cone2_v, cone2_f = make_cone(4.4, 7.5, 1.9, segments=8, rot=math.pi/8)
    cone3_v, cone3_f = make_cone(6.0, 8.8, 1.4, segments=8, rot=0)
    cone4_v, cone4_f = make_cone(7.4, 10.0, 0.85, segments=8, rot=math.pi/8)
    leaves_v, leaves_f = combine_meshes([(cone1_v, cone1_f), (cone2_v, cone2_f), (cone3_v, cone3_f), (cone4_v, cone4_f)])
    return [('Trunk', 'TrunkMat', trunk_v, trunk_f), ('Leaves', 'PineLeafMat', leaves_v, leaves_f)]

# 2. OAK TREE
def build_oak_tree():
    trunk_v, trunk_f = make_cylinder(0, 4.0, 0.55, 0.40, segments=8)
    c_core_v, c_core_f = make_icosphere((0, 5.0, 0), 2.2)
    c_n_v, c_n_f = make_icosphere((0, 5.2, 1.3), 1.6)
    c_s_v, c_s_f = make_icosphere((0, 5.2, -1.3), 1.6)
    c_e_v, c_e_f = make_icosphere((1.3, 5.2, 0), 1.6)
    c_w_v, c_w_f = make_icosphere((-1.3, 5.2, 0), 1.6)
    c_top_v, c_top_f = make_icosphere((0, 6.6, 0), 1.7)
    leaves_v, leaves_f = combine_meshes([
        (c_core_v, c_core_f), (c_n_v, c_n_f), (c_s_v, c_s_f),
        (c_e_v, c_e_f), (c_w_v, c_w_f), (c_top_v, c_top_f)
    ])
    return [('Trunk', 'TrunkMat', trunk_v, trunk_f), ('Foliage', 'OakLeafMat', leaves_v, leaves_f)]

# 3. PALM TREE
def build_palm_tree():
    trunk_parts = []
    for i in range(6):
        by = i * 1.0
        ty = (i + 1) * 1.0
        bx = (i**2) * 0.04
        tx = ((i+1)**2) * 0.04
        v, f = make_cylinder(by, ty, 0.42 - i*0.03, 0.39 - i*0.03, segments=8, offset_x=bx)
        trunk_parts.append((v, f))
    trunk_v, trunk_f = combine_meshes(trunk_parts)

    top_x = 36 * 0.04
    top_y = 6.0
    frond_parts = []
    for a_deg in [0, 60, 120, 180, 240, 300]:
        ang = math.radians(a_deg)
        fx = top_x + math.cos(ang) * 1.8
        fz = math.sin(ang) * 1.8
        fy = top_y - 0.4
        fv, ff = make_box((fx, fy, fz), (2.4, 0.12, 0.8))
        frond_parts.append((fv, ff))
    fronds_v, fronds_f = combine_meshes(frond_parts)
    return [('Trunk', 'TrunkMat', trunk_v, trunk_f), ('Fronds', 'PalmLeafMat', fronds_v, fronds_f)]

# 4. FORTNITE SUBURBAN HOUSE
def build_suburban_house():
    w, d, h = 14.0, 12.0, 5.5
    wall_t = 0.4
    door_w, door_h = 3.0, 2.8
    floor_v, floor_f = make_box((0, 0.2, 0), (w, 0.4, d))
    bw_v, bw_f = make_box((0, h*0.5 + 0.4, -d*0.5 + wall_t*0.5), (w, h, wall_t))
    lw_v, lw_f = make_box((-w*0.5 + wall_t*0.5, h*0.5 + 0.4, 0), (wall_t, h, d))
    rw_v, rw_f = make_box((w*0.5 - wall_t*0.5, h*0.5 + 0.4, 0), (wall_t, h, d))
    side_w = (w - door_w) * 0.5
    fw_l_v, fw_l_f = make_box((-w*0.5 + side_w*0.5, h*0.5 + 0.4, d*0.5 - wall_t*0.5), (side_w, h, wall_t))
    fw_r_v, fw_r_f = make_box((w*0.5 - side_w*0.5, h*0.5 + 0.4, d*0.5 - wall_t*0.5), (side_w, h, wall_t))
    head_h = h - door_h
    dh_v, dh_f = make_box((0, door_h + head_h*0.5 + 0.4, d*0.5 - wall_t*0.5), (door_w, head_h, wall_t))

    walls_v, walls_f = combine_meshes([(floor_v, floor_f), (bw_v, bw_f), (lw_v, lw_f), (rw_v, rw_f), (fw_l_v, fw_l_f), (fw_r_v, fw_r_f), (dh_v, dh_f)])

    p_deck_v, p_deck_f = make_box((0, 0.3, d*0.5 + 1.5), (4.8, 0.3, 3.0))
    p_step_v, p_step_f = make_box((0, 0.15, d*0.5 + 3.2), (4.0, 0.15, 0.8))
    p_col1_v, p_col1_f = make_box((-2.0, 1.8, d*0.5 + 2.7), (0.28, 3.0, 0.28))
    p_col2_v, p_col2_f = make_box((2.0, 1.8, d*0.5 + 2.7), (0.28, 3.0, 0.28))
    p_roof_v, p_roof_f = make_box((0, 3.4, d*0.5 + 1.5), (5.2, 0.35, 3.2))
    porch_v, porch_f = combine_meshes([(p_deck_v, p_deck_f), (p_step_v, p_step_f), (p_col1_v, p_col1_f), (p_col2_v, p_col2_f), (p_roof_v, p_roof_f)])

    r_base_v, r_base_f = make_box((0, h + 0.6, 0), (w * 1.12, 0.45, d * 1.12))
    r_mid_v, r_mid_f = make_box((0, h + 1.25, 0), (w * 0.85, 0.85, d * 0.85))
    r_peak_v, r_peak_f = make_box((0, h + 2.0, 0), (w * 0.55, 0.75, d * 0.55))
    r_ridge_v, r_ridge_f = make_box((0, h + 2.5, 0), (w * 0.22, 0.45, d * 0.22))
    roof_v, roof_f = combine_meshes([(r_base_v, r_base_f), (r_mid_v, r_mid_f), (r_peak_v, r_peak_f), (r_ridge_v, r_ridge_f)])

    ch_v, ch_f = make_box((w*0.32, h + 1.8, -d*0.25), (1.1, 3.2, 1.1))
    ch_cap_v, ch_cap_f = make_box((w*0.32, h + 3.45, -d*0.25), (1.35, 0.18, 1.35))
    chimney_v, chimney_f = combine_meshes([(ch_v, ch_f), (ch_cap_v, ch_cap_f)])

    return [
        ('Walls', 'WallMat', walls_v, walls_f),
        ('Porch', 'TrimMat', porch_v, porch_f),
        ('Roof', 'RoofMat', roof_v, roof_f),
        ('Chimney', 'ChimneyMat', chimney_v, chimney_f)
    ]

# 5. COMMERCIAL STORE (RETAIL ROW)
def build_commercial_store():
    w, d, h = 20.0, 26.0, 7.5
    wall_t = 0.5
    door_w, door_h = 5.0, 3.5
    floor_v, floor_f = make_box((0, 0.2, 0), (w, 0.4, d))
    bw_v, bw_f = make_box((0, h*0.5 + 0.4, -d*0.5 + wall_t*0.5), (w, h, wall_t))
    lw_v, lw_f = make_box((-w*0.5 + wall_t*0.5, h*0.5 + 0.4, 0), (wall_t, h, d))
    rw_v, rw_f = make_box((w*0.5 - wall_t*0.5, h*0.5 + 0.4, 0), (wall_t, h, d))
    side_w = (w - door_w) * 0.5
    fw_l_v, fw_l_f = make_box((-w*0.5 + side_w*0.5, h*0.5 + 0.4, d*0.5 - wall_t*0.5), (side_w, h, wall_t))
    fw_r_v, fw_r_f = make_box((w*0.5 - side_w*0.5, h*0.5 + 0.4, d*0.5 - wall_t*0.5), (side_w, h, wall_t))
    head_h = h - door_h
    dh_v, dh_f = make_box((0, door_h + head_h*0.5 + 0.4, d*0.5 - wall_t*0.5), (door_w, head_h, wall_t))
    p_v, p_f = make_box((0, h + 0.4, 0), (w + 0.4, 0.8, d + 0.4))
    walls_v, walls_f = combine_meshes([(floor_v, floor_f), (bw_v, bw_f), (lw_v, lw_f), (rw_v, rw_f), (fw_l_v, fw_l_f), (fw_r_v, fw_r_f), (dh_v, dh_f), (p_v, p_f)])

    a_v, a_f = make_box((0, 3.5, d*0.5 + 1.4), (16.0, 0.35, 2.8))
    return [
        ('Building', 'WallBrickMat', walls_v, walls_f),
        ('Awning', 'AwningMat', a_v, a_f)
    ]

# 6. TREASURE CHEST
def build_treasure_chest():
    b_v, b_f = make_box((0, 0.35, 0), (1.3, 0.7, 0.9))
    l_v, l_f = make_box((0, 0.8, 0), (1.32, 0.28, 0.92))
    k_v, k_f = make_box((0, 0.55, 0.47), (0.25, 0.35, 0.08))
    g1_v, g1_f = make_box((-0.45, 0.5, 0), (0.12, 0.92, 0.94))
    g2_v, g2_f = make_box((0.45, 0.5, 0), (0.12, 0.92, 0.94))
    metal_v, metal_f = combine_meshes([(k_v, k_f), (g1_v, g1_f), (g2_v, g2_f)])
    wood_v, wood_f = combine_meshes([(b_v, b_f), (l_v, l_f)])
    return [('ChestBody', 'ChestWoodMat', wood_v, wood_f), ('ChestMetal', 'ChestGoldMat', metal_v, metal_f)]

# 7. FACETED BOULDER ROCK
def build_boulder():
    v, f = make_icosphere((0, 0.8, 0), 1.2, jitter=0.35)
    return [('Rock', 'RockMat', v, f)]

# 8. BEACH UMBRELLA
def build_beach_umbrella():
    pole_v, pole_f = make_cylinder(0, 2.5, 0.07, 0.07, segments=6)
    canopy_v, canopy_f = make_cone(2.2, 2.8, 1.8, segments=8)
    return [('Pole', 'TrimMat', pole_v, pole_f), ('Canopy', 'RoofRedMat', canopy_v, canopy_f)]

# 9. STREET LAMP
def build_street_lamp():
    pole_v, pole_f = make_cylinder(0, 4.6, 0.14, 0.09, segments=6)
    head_v, head_f = make_box((0, 4.75, 0), (0.6, 0.4, 0.6))
    return [('Pole', 'RoadMat', pole_v, pole_f), ('Lantern', 'TrimMat', head_v, head_f)]

# 10. PARK BENCH
def build_park_bench():
    seat_v, seat_f = make_box((0, 0.45, 0), (2.4, 0.08, 0.75))
    back_v, back_f = make_box((0, 0.85, -0.32), (2.4, 0.65, 0.08))
    leg1_v, leg1_f = make_box((-1.0, 0.22, 0), (0.12, 0.44, 0.7))
    leg2_v, leg2_f = make_box((1.0, 0.22, 0), (0.12, 0.44, 0.7))
    wood_v, wood_f = combine_meshes([(seat_v, seat_f), (back_v, back_f)])
    legs_v, legs_f = combine_meshes([(leg1_v, leg1_f), (leg2_v, leg2_f)])
    return [('Wood', 'TrunkMat', wood_v, wood_f), ('Legs', 'RoadMat', legs_v, legs_f)]

# 11. SOCCER GOAL
def build_soccer_goal():
    gw, gh, gd = 5.5, 2.4, 1.8
    bar_v, bar_f = make_box((0, gh, 0), (gw, 0.12, 0.12))
    p1_v, p1_f = make_box((-gw*0.5, gh*0.5, 0), (0.12, gh, 0.12))
    p2_v, p2_f = make_box((gw*0.5, gh*0.5, 0), (0.12, gh, 0.12))
    net_v, net_f = make_box((0, gh*0.5, -gd*0.5), (gw, gh, gd))
    frame_v, frame_f = combine_meshes([(bar_v, bar_f), (p1_v, p1_f), (p2_v, p2_f)])
    return [('Frame', 'TrimMat', frame_v, frame_f), ('Net', 'GlassMat', net_v, net_f)]

# 12. 3D MULTI-BLADE GRASS CLUMP (Two-tone base + sunlit tips)
def build_grass_clump():
    blade_specs = [
        (0.00, 0.00, 15,  1.15, 0.22, 0.28),
        (0.12, 0.05, 68,  0.95, 0.20, 0.36),
        (-0.10, 0.08, 125, 1.05, 0.21, 0.34),
        (-0.14, -0.06, 185, 0.88, 0.19, 0.40),
        (0.04, -0.12, 240, 1.08, 0.22, 0.32),
        (0.14, -0.04, 302, 0.92, 0.19, 0.38),
        (-0.04, 0.03, 350, 1.22, 0.23, 0.22),
    ]
    base_meshes = []
    tip_meshes = []
    for bx, bz, yaw, h, w, bend in blade_specs:
        v, bf, tf = make_curved_blade(bx, bz, yaw, h, w, bend)
        base_meshes.append((v, bf))
        tip_meshes.append((v, tf))
    base_v, base_f = combine_meshes(base_meshes)
    tip_v, tip_f = combine_meshes(tip_meshes)
    return [
        ('BladeBase', 'PineLeafMat', base_v, base_f),
        ('BladeTips', 'PalmLeafMat', tip_v, tip_f)
    ]

# 13. 3D TROPICAL COASTAL FERN / BUSH
def build_bush_fern():
    frond_meshes = []
    for i in range(8):
        yaw = i * 45.0 + (12.0 if i % 2 == 1 else 0.0)
        h = 0.85 if i % 2 == 0 else 0.68
        bend = 0.78 if i % 2 == 0 else 0.95
        v, bf, tf = make_curved_blade(0.0, 0.0, yaw, h, 0.36, bend, thickness=0.06)
        frond_meshes.append((v, bf + tf))
    fronds_v, fronds_f = combine_meshes(frond_meshes)
    core_v, core_f = make_icosphere((0, 0.32, 0), 0.38, jitter=0.18)
    return [
        ('BladeFronds', 'PalmLeafMat', fronds_v, fronds_f),
        ('FoliageCore', 'OakLeafMat', core_v, core_f)
    ]

# 14. 3D BEACH STARFISH & SHELL
def build_sand_starfish():
    verts = [(0.0, 0.14, 0.0), (0.0, 0.01, 0.0)] # 0: top center, 1: bottom center
    faces = []
    arms = 5
    r_outer = 0.48
    r_inner = 0.18
    ring_start = 2
    for i in range(arms * 2):
        ang = i * math.pi / arms
        r = r_outer if (i % 2 == 0) else r_inner
        y = 0.04 if (i % 2 == 0) else 0.07
        verts.append((r * math.cos(ang), y, r * math.sin(ang)))
    for i in range(arms * 2):
        curr_i = ring_start + i
        next_i = ring_start + ((i + 1) % (arms * 2))
        faces.append([0, next_i, curr_i])
        faces.append([1, curr_i, next_i])
    return [('PetalStarfish', 'RoofRedMat', verts, faces)]

models = {
    'Tree_Pine.obj': build_pine_tree(),
    'Tree_Oak.obj': build_oak_tree(),
    'Tree_Palm.obj': build_palm_tree(),
    'House_Suburban.obj': build_suburban_house(),
    'Store_Commercial.obj': build_commercial_store(),
    'Chest_Treasure.obj': build_treasure_chest(),
    'Rock_Boulder.obj': build_boulder(),
    'Prop_BeachUmbrella.obj': build_beach_umbrella(),
    'Prop_StreetLamp.obj': build_street_lamp(),
    'Prop_ParkBench.obj': build_park_bench(),
    'Prop_SoccerGoal.obj': build_soccer_goal(),
    'Grass_Clump.obj': build_grass_clump(),
    'Bush_Fern.obj': build_bush_fern(),
    'Sand_Starfish.obj': build_sand_starfish(),
}

out_dirs = [
    'Assets/Models/Environment',
    'Assets/Resources/Environment'
]

for d in out_dirs:
    for filename, parts in models.items():
        p = os.path.join(d, filename)
        write_obj(p, parts)
        print(f"Generated 3D Model: {p}")

print(f"ALL {len(models)} 3D MODELS GENERATED SUCCESSFULLY!")

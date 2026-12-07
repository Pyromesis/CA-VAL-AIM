"""Run with Blender --background --python tools/build-viewmodel-arm.py."""

from math import cos, exp, pi, sin, tau
from pathlib import Path

import bpy


bpy.ops.wm.read_factory_settings(use_empty=True)
vertices, faces, slots = [], [], []
materials = ("Fabric", "Cuff", "Panel", "Trim", "Skin")


def vertex(x, y, z):
    # Author in hand space and convert to Blender's Z-up before exporting.
    vertices.append((x, -z, y))
    return len(vertices) - 1


def face(indices, material):
    faces.append(indices)
    slots.append(material)


def skin(rows, material, loop, band=None):
    steps = len(rows[0])
    for i, (lower, upper) in enumerate(zip(rows, rows[1:])):
        surface = band[i] if band is not None else material
        for j in range(steps if loop else steps - 1):
            next_j = (j + 1) % steps
            face((lower[j], lower[next_j], upper[next_j], upper[j]), surface)
    if loop:
        face(tuple(reversed(rows[0])), material)
        face(tuple(rows[-1]), material)


# Metres from the wrist, the two half-widths, then the centreline offsets.
# Fuller forearm: thick through the muscle belly (z 0.20-0.42 m from the wrist), gently tapered at
# the wrist and at the elbow cut, with the flexor mass riding the ulnar side like a real forearm.
profile = [
    (-0.015, 0.030, 0.023, 0.000, 0.000),
    (0.015, 0.031, 0.0245, 0.000, 0.000),
    (0.045, 0.0345, 0.027, 0.000, 0.000),
    (0.075, 0.0395, 0.0305, -0.001, 0.000),
    (0.115, 0.0465, 0.036, -0.002, 0.001),
    (0.155, 0.056, 0.043, -0.0035, 0.0015),
    (0.195, 0.0645, 0.0495, -0.006, 0.0015),
    (0.240, 0.071, 0.0545, -0.008, 0.000),
    (0.285, 0.076, 0.0585, -0.009, -0.003),
    (0.330, 0.0785, 0.0605, -0.0095, -0.0065),
    (0.380, 0.076, 0.0585, -0.0075, -0.011),
    (0.430, 0.0705, 0.054, -0.004, -0.018),
    (0.480, 0.0645, 0.0505, 0.000, -0.026),
    (0.540, 0.0665, 0.053, 0.006, -0.042),
    (0.620, 0.0735, 0.0595, 0.0115, -0.072),
    (0.720, 0.0795, 0.064, 0.0165, -0.116),
    (0.810, 0.0815, 0.0665, 0.021, -0.160),
    (0.900, 0.0805, 0.0645, 0.024, -0.205),
]


def contour(z, angle, lift=0, wrinkle=0):
    for first, second in zip(profile, profile[1:]):
        if z <= second[0]:
            t = (z - first[0]) / (second[0] - first[0])
            rx, ry, cx, cy = [a + (b - a) * t for a, b in zip(first[1:], second[1:])]
            break
    # Flexor / wrist-extensor muscle masses on each side of the forearm, strongest through the belly,
    # the wrist bones right below the wrist and the subcutaneous ulnare ridge near the elbow.
    envelope = sin(pi * min(1, max(0, z / 0.46))) ** 1.6
    flexor = envelope * (0.0056 * cos(2 * angle - 0.85) + 0.0027 * cos(3 * angle - 1.2))
    wrist = exp(-(((z - 0.055) / 0.045) ** 2)) * 0.0014 * cos(2 * angle + 0.6)
    ulnar = 0.0024 * exp(-(((z - 0.47) / 0.22) ** 2)) * max(0.0, cos(angle - 2.35)) ** 3
    muscle = flexor + wrist + ulnar
    # Sleeve gathers are fine circumferential ribs, strongest just above the cuff and settling quickly.
    gather = 0.35 + 0.65 * exp(-(((z - 0.260) / 0.075) ** 2))
    cloth = (
        wrinkle
        * gather
        * (0.45 * sin(150 * z + 2 * cos(angle)) + 0.18 * sin(243 * z - angle))
    )
    return (
        cx + cos(angle) * (rx + lift + muscle + cloth),
        cy + sin(angle) * (ry + lift + muscle + cloth),
        z,
    )


def tube(sections, material, wrinkle=0, band=None):
    surfaces = None
    if band is not None:
        start, end, band_material = band
        surfaces = [
            band_material if start <= (lower[0] + upper[0]) / 2 <= end else material
            for lower, upper in zip(sections, sections[1:])
        ]
    skin(
        [
            [vertex(*contour(z, tau * j / 40, lift, wrinkle)) for j in range(40)]
            for z, lift in sections
        ],
        material,
        True,
        surfaces,
    )


def applique(z0, z1, angle, half_width, lift, material):
    # Sewn patch follows the arm and has a raised, beveled perimeter.
    rows = []
    for length, width, rise in (
        (0, 0.69, 0),
        (0.09, 1, 0.70),
        (0.22, 1, 1),
        (0.78, 1, 1),
        (0.91, 1, 0.70),
        (1, 0.69, 0),
    ):
        z = z0 + (z1 - z0) * length
        rows.append(
            [
                vertex(
                    *contour(
                        z,
                        angle + half_width * width * side,
                        lift + rise * 0.002 * (1 - side**4),
                    )
                )
                for side in (-1, -0.80, -0.38, 0, 0.38, 0.80, 1)
            ]
        )
    skin(rows, material, False)


def rings(start, end, steps, lift=0):
    return [
        (start + (end - start) * i / steps if i < steps else end, lift)
        for i in range(steps + 1)
    ]


def seam(z0, z1, angle, material):
    rows = []
    for i in range(18):
        u = i / 17
        z = z0 + (z1 - z0) * u
        lift = 0.0058 + 0.0007 * sin(pi * u)
        rows.append(
            [
                vertex(
                    *contour(z, angle + 0.17 * sin(pi * u) + side * 0.028, lift, 0.0014)
                )
                for side in (-1, 0, 1)
            ]
        )
    skin(rows, material, False)


# The skin continues underneath the gauntlet and well past the sleeve opening.
tube(rings(-0.014, 0.269, 52), 4)
tube(
    [
        (-0.012, 0.0020),
        (-0.003, 0.0028),
        (0.018, 0.0038),
        (0.038, 0.0037),
        (0.055, 0.0034),
        (0.062, 0.0026),
        (0.067, 0),
    ],
    1,
)
tube([(0.041, 0.0032), (0.044, 0.0052), (0.051, 0.0054), (0.054, 0.0032)], 2)
applique(0.018, 0.058, -0.81, 0.40, 0.0054, 2)
applique(0.028, 0.048, -0.81, 0.14, 0.0075, 3)
applique(0.032, 0.044, -0.81, 0.064, 0.0094, 1)

# Rounded hem and inset seams read as stitched textile around the curved sleeve.
tube(
    [
        (0.239, 0),
        (0.241, 0.0032),
        (0.245, 0.0074),
        (0.250, 0.0090),
        (0.255, 0.0092),
        (0.261, 0.0074),
        (0.265, 0.0060),
        (0.269, 0.0076),
        (0.277, 0.0076),
        (0.284, 0.0050),
    ]
    + rings(0.288, 0.900, 69, 0.0032),
    0,
    0.0009,
    band=(0.243, 0.263, 2),
)
for angle in (-0.20, -2.62):
    seam(0.279, 0.568, angle, 2)
applique(0.288, 0.369, -0.91, 0.54, 0.0060, 1)
applique(0.296, 0.358, -0.91, 0.35, 0.0074, 2)
for angle in (-1.10, -0.91, -0.72):
    applique(0.308, 0.331, angle, 0.040, 0.0100, 3)

mesh = bpy.data.meshes.new("Forearm")
mesh.from_pydata(vertices, [], faces)
mesh.update()
arm = bpy.data.objects.new("Forearm", mesh)
bpy.context.collection.objects.link(arm)
for name, color in zip(
    materials,
    [
        (0.235, 0.285, 0.270),  # sleeve: deep slate-olive, reads as cloth not plastic
        (0.105, 0.115, 0.125),  # cuff: near-black ribbed fabric
        (0.340, 0.360, 0.310),  # panel: patched olive
        (0.570, 0.245, 0.085),  # trim: burnt orange
        (0.545, 0.325, 0.235),  # skin: warm tan, not orange
    ],
):
    material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1)
    mesh.materials.append(material)
for polygon, material in zip(mesh.polygons, slots):
    polygon.material_index = material
    polygon.use_smooth = len(polygon.vertices) == 4

bpy.context.view_layer.objects.active = arm
arm.select_set(True)
output = (
    Path(__file__).resolve().parents[1]
    / "CaValAim"
    / "assets"
    / "weapons"
    / "viewmodel_forearm.glb"
)
bpy.ops.export_scene.gltf(
    filepath=str(output), export_format="GLB", use_selection=True, export_yup=True
)

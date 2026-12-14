"""Pen strokes of the word in writing order, as centre-line waypoints in demo space (viewBox 0 0 584 906).

Waypoints were read from the skeleton of the Aref Ruqaa Bold outlines (see fit_widths.py) and are turned into
smooth cubic Beziers with a Catmull-Rom spline. Letters are listed in writing order (right to left in the word).
"""
STROKES = [
    # id, letter, glyph index in visual order (0 = leftmost), waypoints, lift weight BEFORE the stroke (length units)
    ("mim", "\u0645", 4, [(408.5, 335.5), (402, 341), (396, 348), (391.5, 354.5), (384, 359.8), (376.5, 361.8),
                          (368.5, 363.3), (364, 361.8), (362, 356.5), (361.7, 351.5), (362.4, 346.5)], 0),
    ("dal", "\u062f", 3, [(360, 361), (349, 365.5), (341, 369.8), (331, 369.7), (322, 368.5), (313, 367.6)], 3),
    ("alif", "\u0627", 2, [(318.7, 293.5), (315.3, 313), (317, 341), (313.3, 361)], 12),
    ("ra", "\u0631", 1, [(295.5, 344.5), (291.5, 352.5), (285, 358), (277, 362), (267.5, 366.5), (258, 371),
                         (249.5, 373.6), (241.5, 374.9)], 12),
    ("kaf-body", "\u0643", 0, [(226.5, 356.5), (218, 360.5), (210, 364), (200, 366.3), (190, 369), (180, 367),
                               (174, 361), (172.3, 355), (173.5, 345), (180, 332), (188, 323.3), (194, 319.8),
                               (200, 317.4), (205, 316), (209, 317.8), (209.5, 323.5), (208, 333), (200, 339.3),
                               (191.5, 350.5), (190, 352)], 12),
    ("kaf-top", "\u0643", 0, [(234, 288.5), (231.2, 307.5), (232.5, 336), (230, 353)], 12),
]

# mask stroke width per stroke, from fit_widths.py (own outline fully covered, as little of the later strokes as possible)
WIDTHS = {}


def bezier_path(pts):
    """Catmull-Rom through pts as one cubic Bezier path string."""
    p = [pts[0]] + list(pts) + [pts[-1]]
    segs = []
    for i in range(1, len(p) - 2):
        p0, p1, p2, p3 = p[i - 1], p[i], p[i + 1], p[i + 2]
        c1 = (p1[0] + (p2[0] - p0[0]) / 6, p1[1] + (p2[1] - p0[1]) / 6)
        c2 = (p2[0] - (p3[0] - p1[0]) / 6, p2[1] - (p3[1] - p1[1]) / 6)
        segs.append((p1, c1, c2, p2))
    return segs


def fmt(v):
    return ("%.1f" % v).rstrip("0").rstrip(".")


def to_d(segs):
    d = "M%s %s" % (fmt(segs[0][0][0]), fmt(segs[0][0][1]))
    for _, c1, c2, e in segs:
        d += "C%s %s %s %s %s %s" % (fmt(c1[0]), fmt(c1[1]), fmt(c2[0]), fmt(c2[1]), fmt(e[0]), fmt(e[1]))
    return d


def sample(segs, n=24):
    out = []
    for a, b, c, d in segs:
        for k in range(n):
            t = k / n
            u = 1 - t
            out.append((u**3 * a[0] + 3 * u * u * t * b[0] + 3 * u * t * t * c[0] + t**3 * d[0],
                        u**3 * a[1] + 3 * u * u * t * b[1] + 3 * u * t * t * c[1] + t**3 * d[1]))
    out.append(segs[-1][3])
    return out


def length(segs):
    pts = sample(segs, 40)
    return sum(((pts[i + 1][0] - pts[i][0]) ** 2 + (pts[i + 1][1] - pts[i][1]) ** 2) ** .5 for i in range(len(pts) - 1))

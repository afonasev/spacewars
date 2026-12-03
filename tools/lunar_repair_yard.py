"""Bake the two closed service bays at the eastern entrance of the Sea of Silence."""
import numpy as np


def paint_repair_yard(rgb, x, z, coverage, fold, grit, fade, mix):
    rows = np.flatnonzero(abs(z[:, 0]) < 9)
    cols = np.flatnonzero((x[0] > 170) & (x[0] < 192))
    area = (slice(rows[0], rows[-1]+1), slice(cols[0], cols[-1]+1))
    px, pz, hard = x[area], z[area], coverage[area]
    grain, ripple, surface = grit[area], fold[area], rgb[area]

    def bay(u, v):
        # Distances in metres. Only the frame and the paint follow the chamfer.
        a, b = abs(u), abs(v)
        frame = np.maximum.reduce([a-5.0, b-1.95, (a+b-6.57)*.707])
        corners = (1-fade(.13,.25,abs(frame-.29))) * (a>3.76) * (b>.96)
        surface[:] = mix(surface, np.array([222,170,75]), hard*corners*(.90+.13*grain))
        surround = 1-fade(-.06,.06,frame)
        lip = 1-fade(-.06,.06,np.maximum(a-4.64,b-1.57))
        # Two broad galvanized covers meet at a dark joint under the drain.
        joint = 1-fade(.085,.17,a)
        bevel = np.exp(-((v-1.40)/.11)**2) - np.exp(-((v+1.40)/.13)**2)
        finish = 6*ripple + 7*grain + 23*bevel - 67*joint + 5*(u<0)
        steel = np.array([174,181,180]) + finish[...,None]
        vault = mix(np.array([53,58,60]), steel, lip)
        # One rectangular grate spans the joint. Three wide slots survive mipmapping.
        drain = 1-fade(-.05,.06,np.maximum(a-.78,b-.71))
        slot = (1-fade(.065,.13,np.minimum(abs(b-.39),b))) * (1-fade(.53,.65,a))
        grate = np.array([120,125,124]) - (81*slot)[...,None]
        vault = mix(vault, grate, drain)
        surface[:] = mix(surface, vault, hard*surround)

    bay(px-178, pz+4)
    bay(pz-2, 187-px)

"""Bake the lunar bridge steel, abutment faces and dust into the district atlas."""
from pathlib import Path

import numpy as np
from PIL import Image


def paint_bridge_finishes(rgb, x, z, coverage, fold, grit, fade, mix):
    # Two cropped, de-lit fracture studies from the approved lunar crossing art.
    source = Path(__file__).resolve().parents[1] / 'design/lunar-bridges/fracture-faces.png'
    faces = np.asarray(Image.open(source), dtype=np.float32) - 128
    for turn in (1, -1):
        col = np.flatnonzero((-103 < turn*x[0]) & (turn*x[0] < -32))
        row = np.flatnonzero((24 < turn*z[:, 0]) & (turn*z[:, 0] < 86))
        crop = np.s_[row.min():row.max()+1, col.min():col.max()+1]
        px, pz = turn*x[crop], turn*z[crop]
        ripple, grain = fold[crop], grit[crop]
        color = rgb[crop]

        # Adjacent cross sections of the existing skewed fissure, in world metres.
        ends = [-102, -81.2, -51.2, -34]
        north = np.interp(px, ends, [58, 63.2, 60.4, 56.4])
        south = np.interp(px, ends, [44.4, 48, 46, 48.4])
        u = px + 81.2
        edge = np.maximum(-u, u-30)
        reach = 2 + 1.4*np.clip(np.minimum(u, 30-u)/1.5, 0, 1)
        outward = np.maximum(pz-north, south-pz)
        depth = np.clip((pz-south)/(north-south), 0, 1)

        # The two shoulders receive different fracture faces, reversed at the south bridge.
        right = px > -66.2
        t = np.where(right, (px+51.2)/17.2, (px+102)/20.8)
        side = np.logical_xor(right, turn<0)
        tx = np.clip(np.rint(255*np.where(turn>0,t,1-t)), 0, 255).astype(int)
        # Reflect at the lip so the thin exposed shelf has varied grain too.
        face_v = 1-(pz-south)/(north-south)
        face_v = 1-abs(np.remainder(face_v,2)-1)
        ty = np.rint(face_v*95).astype(int)
        chips = faces[ty, tx + side.astype(int)*256]
        exposure = (1-fade(10, 17, edge)) * fade(-.2,.35,edge)
        shelf = 1-fade(-.2, 2.2, outward + 2.3*ripple + grain)
        stone = np.array([119, 111, 108]) + (chips*1.35 + 17*ripple + 7*grain)[..., None]
        color[:] = mix(color,stone,exposure*shelf)

        # Powder fans narrow towards the thresholds and break up into the original soil.
        drift = abs(u-15 + 1.1*ripple) / (9+.14*np.maximum(outward,0))
        fan = (1-fade(.55,1.3,drift)) * (1-fade(3,19,outward+4*ripple))
        lanes = np.exp(-((abs(u-15-.10*outward-ripple)-5)/1.4)**2)
        color += (fade(2.4,4.1,outward)*fan*(12+13*grain-14*lanes))[..., None]

        # Recessed plate edges jog at different points down the span.
        seam = np.full(px.shape, 100.)
        plate = np.zeros(px.shape)
        for offset, jog, shift in [(6.2,.32,.88),(15,.55,-.82),(23.8,.67,.95)]:
            distance = abs(u-offset-np.where(depth>jog,shift,0))
            elbow = abs(depth-jog)*(north-south)
            between = (u>min(offset,offset+shift)) & (u<max(offset,offset+shift))
            seam = np.minimum(seam,np.where(between,np.minimum(distance,elbow),distance))
            plate += (u>offset+np.where(depth>jog,shift,0))*(3 if shift>0 else -6)
        across_joint = abs(outward-.25)
        inset = np.minimum(seam,across_joint)
        wear = np.exp(-((abs(u-15)-5.4)/(1.65+.4*ripple))**2)
        steel = np.array([100,112,123]) + (plate + 17*ripple + 9*grain - 15*wear)[...,None]
        steel += (8*np.exp(-((inset-.22)/.13)**2) - 38*(1-fade(.045,.18,inset)))[...,None]
        # Zinc edge strips, faded short ochre threshold marks, and embedded anchor pairs.
        shoulder = np.minimum(u,30-u)
        rail = 1-fade(.19,.34,abs(shoulder-1.42))
        # Short ribbed service panels sit inside the longitudinal rail.
        bay = abs(np.remainder(pz-(north+south)*.5+2.6,5.2)-2.6)
        panel = (1-fade(.48,.63,abs(shoulder-2.85))) * (1-fade(1.48,1.66,bay))
        panel *= 1-fade(-1.6,-.9,outward)
        ribs = np.cos((pz+.35*shoulder)*np.pi*2/.64)
        steel += (panel*(-15+9*ribs))[...,None]
        marks = (1-fade(.14,.28,abs(np.remainder(u-2+3.25,6.5)-3.25))) * (1-fade(.47,.68,abs(outward-1.58)))
        steel = mix(steel,np.array([179,148,100]),np.maximum(marks,rail*.58)*(.81+.18*grain))
        studs = np.hypot(np.remainder(u-2+2.5,5)-2.5, abs(outward-2.65))
        steel += (18*np.exp(-((studs-.19)/.1)**2)-32*(1-fade(.09,.17,studs)))[...,None]
        dust = (.16+.26*fan)*(1-fade(.1,2.1,abs(reach-outward)+.4*ripple))
        steel = mix(steel,color,dust)
        mask = (edge<=0) & (outward<=reach)
        color[:] = mix(color,steel,mask*coverage[crop])

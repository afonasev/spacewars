"""Bake the Sea of Silence district albedo (RGB) and hard-cover footprint (A).

World X runs east and Z north. Each pixel covers the same distance on both axes.
The lunar shader adds its repeatable rock grain, impacts and actual hill relief.
"""
from pathlib import Path
import math
import random

import numpy as np
from PIL import Image, ImageChops, ImageDraw
from lunar_bridge_finish import paint_bridge_finishes
from lunar_repair_yard import paint_repair_yard

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / 'unity/Assets/Spacewars/Content/Resources/Environment/MirrorDistricts.png'
WIDTH, HEIGHT = 4096, 2048
SCALE = WIDTH / 448
rng = np.random.default_rng(21112026)
placement = random.Random(21112026)
x, z = np.meshgrid((np.arange(WIDTH, dtype=np.float32) + .5) / SCALE - 224,
                   112 - (np.arange(HEIGHT, dtype=np.float32) + .5) / SCALE)


def noise(cells):
    source = Image.fromarray(rng.integers(0, 256, (cells, cells*2), dtype=np.uint8))
    return np.asarray(source.resize((WIDTH, HEIGHT), Image.Resampling.BICUBIC), dtype=np.float32) / 255. - .5


def fade(lo, hi, v):
    t = np.clip((v-lo)/(hi-lo), 0, 1)
    return t*t*(3-2*t)


def mix(a, b, weight):
    return a + (b-a)*weight[..., None]


broad, fold, grit = noise(8), noise(32), noise(180)
warped_z = z + 9*broad + 4*np.sin(x/26)
side = fade(27, 129, abs(x) + 22*broad + 8*fold)
north = fade(27, 66, warped_z)
south = fade(26, 62, -warped_z)
west = x < 0
ground = np.full((HEIGHT, WIDTH, 3), (149, 146, 147), dtype=np.float32)
# Warm fan, blue basalt and terracotta dust on the west; graphite, mauve and ochre on the east.
def banks(left, right):
    return np.where(west[..., None], left, right).astype(np.float32)


district = mix(banks((110, 129, 152), (160, 136, 151)),
               banks((203, 191, 169), (103, 103, 116)), north)
district = mix(district, banks((174, 121, 99), (190, 160, 108)), south)
ground = mix(ground, district, side)

# Long mineral beds follow different directions on each bank. The fan's rays
# originate outside the playable corner.
rays = np.arctan2(z-107, x+219)
fan = np.cos(rays*31 + 1.5*fold)
flow = np.sin(z*.36 + np.sin(x*.056)*4 + np.sin(x*.13+z*.04) + 3*fold)
beds = np.sin((z-.35*x)*.44 + 2.4*broad + 2.5*fold)
detail = np.where(west, north*fan*7+(1-north)*flow*8,
                  north*np.maximum(0,beds-.58)*29 + south*beds*8)
# Narrow streaks run inside the broad beds, breaking up where later dust buried them.
streaks = np.sin(z*1.13 + np.sin(x*.058)*11 + np.sin(x*.135+z*.06)*2.4 + 9*fold + grit)
west_lamina = fade(.55,.98,streaks)*fade(-.2,.22,fold)*(1-north)
east_lamina = fade(.72,.99,np.sin((z-.35*x)*.92 + 6*broad+6*fold+grit))
detail += np.where(west,west_lamina*19, east_lamina*(14*north+15*south))
ground += (side*detail + broad*19 + fold*10 + grit*5)[..., None]

# Indexed pavement makes a single footprint for rendering, minimap and vehicle trails.
materials = [(0,0,0),(131,129,125),(157,151,142),(109,111,116),(89,96,103),
             (151,131,115),(149,143,135),(172,161,139),
             (144,150,151),(191,185,173),(52,56,60)]
# Subpixel slab edges, grilles and cables share one indexed source for colour and coverage.
PAINT_SCALE = 2*SCALE
paint = Image.new('P', (2*WIDTH, 2*HEIGHT))
paint.putpalette([channel for color in materials for channel in color])
paint.info['transparency'] = 0
draw = ImageDraw.Draw(paint)


def tile(points, material):
    draw.polygon([((px+224)*PAINT_SCALE,(112-pz)*PAINT_SCALE) for px,pz in points], fill=material)


def polygon(cx, cz, radius, count, material, rotation=0):
    tile([(cx+radius*math.cos(rotation+i*2*math.pi/count),
           cz+radius*math.sin(rotation+i*2*math.pi/count)) for i in range(count)], material)


def lane(a, b, width, steel=False):
    dx,dz = b[0]-a[0], b[1]-a[1]
    length = math.hypot(dx,dz)
    dx,dz = dx/length,dz/length
    def point(t, off):
        return (a[0]+dx*t-dz*off, a[1]+dz*t+dx*off)
    def slab(start,end,lo,hi,mat):
        tile([point(start,lo),point(end,lo),point(end,hi),point(start,hi)],mat)
    slab(0,length,-width/2,width/2,3)
    count=max(1,round(length/5))
    for i in range(count):
        start,end=length*i/count+.15,length*(i+1)/count-.15
        slab(start,end,-width/2+.24,width/2-.24,4 if steel else placement.choice([1,2,6]))
        if steel or i%4==2:
            for k in range(4):
                t=start+(end-start)*(.26+.15*k)
                slab(t,t+.2,-width*.29,width*.29,3 if steel else 4)


def arc(cx,cz,radius,start,end,width,pieces):
    for i in range(pieces):
        a=math.radians(start+(end-start)*i/pieces+.45)
        b=math.radians(start+(end-start)*(i+1)/pieces-.45)
        tile([(cx+r*math.cos(t),cz+r*math.sin(t))
              for r,t in [(radius-width/2,a),(radius+width/2,a),
                          (radius+width/2,b),(radius-width/2,b)]],placement.choice([2,6,7]))


# Aprons stay outside the working octagons. Joined concrete slabs break at expansion seams.
for bank in [-1,1]:
    for row in [82.8,20,-20,-82.8]:
        polygon(bank*203.2,row,17.8,8,3,math.pi/8)
        polygon(bank*203.2,row,17.1,8,2,math.pi/8)
    for top,bottom in [(82.8,20),(20,-20),(-20,-82.8)]:
        lane((bank*203.2,top),(bank*203.2,bottom),6.8)
    for row in [55.6,-55.6]:
        lane((bank*198,np.sign(row)*74),(bank*173,row),7)
        lane((bank*173,row),(bank*156,row),7)

for radius in [37,48,61]:
    arc(-213,103,radius,-81,-5,2.0,14)
for angle in [-8,-21,-36,-53,-71]:
    t=math.radians(angle)
    lane((-213+24*math.cos(t),103+24*math.sin(t)),
         (-213+49*math.cos(t),103+49*math.sin(t)),1.0)
lane((-203,20),(-174,6),7)
lane((-174,6),(-151,-12),7)
lane((-151,-12),(-119,-17),7)
lane((-119,-17),(-90,-25.2),6.5)
lane((-90,-25.2),(-66,-25.2),6)
for radius in [29,48]:
    arc(-205,-103,radius,4,84,1.6,11)
for deg in [12,32,52,71]:
    t=math.radians(deg)
    lane((-205+15*math.cos(t),-103+15*math.sin(t)),
         (-205+54*math.cos(t),-103+54*math.sin(t)),1.35)
for px in [108,127,146]:
    lane((px,66),(px+34,102),5.8,True)
for px in [111,134]:
    lane((px,-103),(px+39,-74),4.6,True)

# Small islands of hexagonal repair slabs taper into the surrounding regolith.
yard_cover = Image.new('L',paint.size)
yard_draw = ImageDraw.Draw(yard_cover)
for ix in range(6):
    for iz in range(-2,3):
        if (ix,iz) in [(0,2),(0,-2),(1,-2),(5,2),(3,2)]: continue
        cx=150+ix*7.5
        cz=iz*8.66+(ix%2)*4.33
        broken = (ix,iz) in {(0,-1),(1,1),(2,-2),(2,2),(4,-2)}
        def slab(radius):
            pts=[(cx+radius*math.cos(j*math.pi/3),cz+radius*math.sin(j*math.pi/3)) for j in range(6)]
            if broken:
                # Irregular fracture face; surviving half points back to the yard.
                pts=[pts[0],pts[1],(cx+.55,cz+1.4),(cx-.65,cz+.3),(cx+.2,cz-1.3),pts[5]]
            return pts
        tile(slab(4.96),3)
        tile(slab(4.71),placement.choice([1,5,6]))
        # Narrow bevel on the north edge and two recessed service fasteners.
        # Keep the cut faces of damaged panels and their exposed soil intact.
        corners=slab(4.71)
        top=[p for p in corners if p[1]>cz+3.8]
        if len(top)==2:
            tile([top[0],top[1],(top[1][0],top[1][1]-.14),(top[0][0],top[0][1]-.14)],8)
            for bx,bz in top:
                bx+=(cx-bx)*.21
                bz+=(cz-bz)*.21
                polygon(bx,bz,.19,6,10)
                polygon(bx,bz+.035,.105,6,8)
        yard_draw.polygon([((px+224)*PAINT_SCALE,(112-pz)*PAINT_SCALE) for px,pz in slab(4.96)],fill=255)

def central_relay_apron():
    # Paired edges follow the conduit elbow. The east end tucks under the capture ring.
    sections = [((-13.7, 3.03), (-13.7, .98)),
                ((-13.35, 3.36), (-13.35, .63)),
                ((-9.40, 3.36), (-9.40, .63)),
                ((-6.64, 1.52), (-7.36, -1.42)),
                ((-5.85, 1.52), (-5.85, -1.42))]
    for (top, bottom), (next_top, next_bottom) in zip(sections, sections[1:]):
        tile([top, next_top, next_bottom, bottom], 3)
        tile([(top[0], top[1]-.12), (next_top[0], next_top[1]-.12),
              (next_bottom[0], next_bottom[1]+.12), (bottom[0], bottom[1]+.12)], 9)
    # Expansion joints between the hatch plinth, the angled slab and the threshold.
    for top, bottom in sections[2:4]:
        tile([top, (top[0]+.14, top[1]), (bottom[0]+.14, bottom[1]), bottom], 3)

    # A thin collar of disturbed regolith peters out into the surrounding soft soil.
    rows = slice(int((112-6)*SCALE), math.ceil((112+4)*SCALE))
    cols = slice(int((224-17)*SCALE), math.ceil((224-5)*SCALE))
    px, pz = x[rows, cols], z[rows, cols]
    center = np.interp(px, [-13.7, -9.4, -6.9], [2, 2, 0])
    offset = np.hypot(np.maximum(-13.1-px, 0), pz-center)
    margin = (1-fade(1.35, 2.8, offset+.55*grit[rows, cols])) * (1-fade(-7.3, -6, px))
    ground[rows, cols] += (margin*(9+6*grit[rows, cols]))[..., None]


# A flush cable trench and a single maintenance hatch connect each relay to its ground equipment.
for rz in [81.6,0,-81.6]:
    side=-1 if rz<0 else 1
    route=[(0,rz),(-7*side,rz),(-9*side,rz+2*side),(-12*side,rz+2*side)]
    if rz == 0:
        central_relay_apron()
    for a,b in zip(route,route[1:]):
        dx,dz=b[0]-a[0],b[1]-a[1]
        length=math.hypot(dx,dz)
        # Two graphite covers with a recessed centre joint run to the central hatch.
        bands = ((.49,10),(.38,8),(.12,10)) if rz == 0 else ((.39,3),(.19,6))
        for half,material in bands:
            u,v=-dz*half/length,dx*half/length
            tile([(a[0]+u,a[1]+v),(b[0]+u,b[1]+v),(b[0]-u,b[1]-v),(a[0]-u,a[1]-v)],material)
    hx,hz=route[-1]
    for w,h,mat in [(1.38,1.06,3),(1.15,.83,4)]:
        tile([(hx-w,hz-h),(hx+w,hz-h),(hx+w,hz+h),(hx-w,hz+h)],mat)
    for off in [-.62,0,.62]:
        tile([(hx+off-.08,hz-.58),(hx+off+.08,hz-.58),(hx+off+.08,hz+.58),(hx+off-.08,hz+.58)],2)
# The deck spans plan columns 397–472. Each sill follows its skewed
# bank exactly; the compressed dust beyond it remains a soft trail surface.
for turn in (-1, 1):
    local_x, local_z = turn*x, turn*z
    left, right = -81.2, -51.2
    across = (local_x-left)/(right-left)
    for direction, start, end in [(1,63.2,60.4),(-1,48.0,46.0)]:
        bank_z = start+(end-start)*across
        distance = direction*(local_z-bank_z)
        def at(t, outward):
            return turn*(left+(right-left)*t), turn*(start+(end-start)*t+direction*outward)
        # Steel runs onto existing ground. The two outside corners are clipped.
        tile([at(0,-.12),at(1,-.12),at(1,2),at(.95,3.4),at(.05,3.4),at(0,2)],4)
        tile([at(0,0),at(1,0),at(1,-8.2),at(0,-8.2)],4)
        lateral = local_x-(left+right)/2
        bend = distance*.07 + fold*.75
        tracks = np.exp(-((abs(lateral-bend)-4.6)/(1.17+.04*np.clip(distance,0,18)))**2)
        wear = tracks*fade(.9,2.5,distance)*(1-fade(4,18+4*fold,distance))
        ground *= (1-wear*(.14+.05*grit))[...,None]

# Dust collects around the separate footings rather than outlining a rectangle.
for center_x in (-211.6,211.6):
    for center_z in (-100,100):
        dx, dz = x-center_x,z-center_z
        radius = np.hypot(dx/6.2,dz/3.8)
        dust = (1-fade(.66,1.42,radius+.23*fold+.10*grit))
        ground += (dust*(6+8*grit))[...,None]

finish = np.asarray(paint.convert('RGBA').resize((WIDTH, HEIGHT), Image.Resampling.BOX))
coverage = finish[...,3].astype(np.float32)/255
paving = finish[...,:3].astype(np.float32)
# Subtle metre-scale slab joints and dust tie the aprons into their surroundings.
joint = np.minimum(abs(np.remainder(x+2.5,5)-2.5),abs(np.remainder(z+2.5,5)-2.5))
paving += (fold*15+grit*9-8*(1-fade(.06,.30,joint)))[...,None]
paving = mix(paving,ground,.12+.18*fade(-.15,.41,fold))
# Loose soil covers the broken field edge; buried patches take wheel prints.
outer = (np.asarray(yard_cover.resize((WIDTH,HEIGHT),Image.Resampling.BOX))>127)*(1-fade(150,181,x)+.55*fade(9,19,abs(z)))
burial = np.clip(outer*(.32+.69*fold+.78*grit),0,1)
paving = mix(paving,ground,fade(.06,.67,burial))
coverage *= 1-fade(.46, .82, burial)
rgb = mix(ground,paving,coverage)
# Finish the western observatory in RGB only. Its existing hard-cover footprint
# also governs dust and vehicle tracks. Work inside the northwest district crop.
def finish_west_observatory():
    rows = slice(0, math.ceil((112 - 39) * SCALE))
    cols = slice(0, math.ceil((-141 + 224) * SCALE))
    area = (rows, cols)
    px, pz = x[area], z[area]
    ripple, grain = fold[area], grit[area]
    hard = coverage[area]
    surface = rgb[area]
    # Two asymmetric impact fans with broken rays, leaving quiet dust near the HQ.
    for cx, cz, radius, heading in [(-186, 103, 2.15, -.41), (-150, 88, 1.15, 2.65)]:
        dx, dz = px - cx, pz - cz
        angle = np.arctan2(dz, dx)
        radial = np.hypot(dx, dz) / radius
        rim = radial + .085*np.sin(3*angle) + .08*ripple
        ray = (.5 + .5*np.cos(13*angle + 1.6*np.sin(7*angle+.3) + 2.4*ripple + .12*radial))**3
        plume = np.maximum(0, np.cos(angle-heading))**2
        ejecta = (1-fade(1, 2+5*plume+2.6*ray, radial)) * fade(.8, 1.2, radial)
        sunward = np.cos(angle-.92)
        shade = 18*ejecta*(.22+.78*ray)*(.36+.64*plume)
        shade += (14+20*sunward)*np.exp(-((rim-1)/.16)**2)
        shade -= (15+13*sunward)*(1-fade(.60, .98, rim))
        surface += ((1-hard)*shade)[..., None]

    # Precast wedge slabs on the existing octagonal apron. Use the actual
    # octagon support lines to align rings and expansion joints with the curb.
    dx, dz = px + 203.2, pz - 82.8
    abs_x, abs_z = abs(dx), abs(dz)
    octagon = np.maximum(np.maximum(abs_x, abs_z), (abs_x+abs_z)/math.sqrt(2))
    bearing = np.arctan2(dz, dx)
    phase = (bearing + math.pi/8) / (math.pi/8)
    radial_joint = abs(phase-np.rint(phase))*math.pi/8*np.hypot(dx, dz)
    band_joint = abs(octagon-13.2)
    joints = 1-fade(.08, .28, np.minimum(radial_joint, band_joint))
    bevel = np.exp(-((np.minimum(radial_joint, band_joint)-.32)/.14)**2)
    slab = np.cos(2.4*np.floor(phase) + 1.7*(octagon>13.2))
    # Retain low, irregular dust along the outer edges of the concrete.
    dust = fade(14.55, 16.25, octagon + ripple*1.1 + grain*.4)
    concrete = np.array([146, 150, 149]) + (5*slab + 11*ripple + 7*grain - 37*joints + 9*bevel)[..., None]
    concrete = mix(concrete, ground[area], dust*.65)
    apron = hard * (1-fade(16.05, 16.43, octagon))
    surface[:] = mix(surface, concrete, apron)

    # Faded ochre paint is confined to the hard approach at the south entry.
    marks = (1-fade(.12, .26, abs(abs(dx)-2.15))) * (1-fade(.78, 1.0, abs(dz+16.9)))
    surface[:] = mix(surface, np.array([201, 168, 102]), marks*hard*(.77+.22*grain))

    # Engraved graduations follow the three existing calibration arcs, with
    # longer marks at each fifth division, masked by the original slab gaps.
    ax, az = px + 213, pz - 103
    radius = np.hypot(ax, az)
    theta = np.degrees(np.arctan2(az, ax))
    sweep = fade(-81, -80.3, theta)*(1-fade(-5.7, -5, theta))
    for arc_radius in (37, 48, 61):
        offset = radius-arc_radius
        division = (theta+81)*arc_radius*math.pi/180 / 1.32
        number = np.rint(division)
        line = 1-fade(.055, .15, abs(division-number)*1.32)
        length = np.where(number % 5 == 0, .98, .51)
        groove = line*fade(-.82, -.65, offset)*(1-fade(-.72+length, -.58+length, offset))
        face = (1-fade(.68, .99, abs(offset)))*hard*sweep
        finish = np.array([143, 145, 141]) + (11*ripple + 8*grain - 45*groove)[..., None]
        surface[:] = mix(surface, finish, face*.88)


finish_west_observatory()
paint_bridge_finishes(rgb, x, z, coverage, fold, grit, fade, mix)
paint_repair_yard(rgb, x, z, coverage, fold, grit, fade, mix)
rgba = np.dstack((np.clip(rgb,0,255).astype('uint8'),np.rint(coverage*255).astype('uint8')))
Image.fromarray(rgba).save(OUTPUT)
# Steel lanes, covers and repair plates use their authored outlines. The existing
# alpha channel continues to specify where exposed paving gives way to regolith.
steel = paint.point([255 if i in (4, 8, 10) else 0 for i in range(256)], mode="L")
ImageChops.lighter(steel, yard_cover).resize((WIDTH//2, HEIGHT//2), Image.Resampling.BOX).save(
    OUTPUT.with_name("MirrorSteel.png"))

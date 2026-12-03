"""Bake local, straight-alpha ground paintings. The capture radius is one UV-space unit."""
from pathlib import Path
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1] / 'unity/Assets/Spacewars/Content/Resources'
SIZE = 1024
z, x = np.mgrid[:SIZE, :SIZE]
x = (x + .5) * 4 / SIZE - 2
z = 2 - (z + .5) * 4 / SIZE
r = np.hypot(x, z)
angle = np.arctan2(z, x)
rng = np.random.default_rng(3112026)
grain = rng.normal(0, 1, r.shape)


def layer(color, detail=0):
    return np.asarray(color) + np.broadcast_to(detail, r.shape)[..., None]


def mix(source, target, coverage):
    a = np.clip(coverage, 0, 1)[..., None]
    return source * (1-a) + target * a


def nereida_deck(tone, noise, texels):
    # Radial steel panels meet a removable outer service ring. Keep the snow
    # streaks continuous across the joints; the brushed finish follows each panel.
    sector = np.floor((angle + np.pi/8) / (np.pi/4))
    local = angle - sector*np.pi/4
    along, across = r*np.cos(local), r*np.sin(local)
    brush = np.sin(across*410 + .6*np.sin(along*29)) + .55*np.cos(across*217)
    tone += (3.4*np.cos(sector*1.7) + 1.8*brush)[...,None]

    def band(distance, half_width):
        return np.clip((half_width - abs(distance))*texels + .5, 0, 1)

    spoke = np.abs(r*np.sin(np.pi/8-np.abs(local)))
    seams = np.maximum(band(spoke,.0055), band(r-.775,.009))
    tone = mix(tone, layer((31,49,61),noise*2), seams)
    tone = mix(tone, layer((77,99,110),noise*3), band(r-.792,.004))
    tone = mix(tone, layer((53,75,89),noise*4 + grain), r>.813)
    tone = mix(tone, layer((37,56,70),noise*2), band(r-.837,.013))
    # Paired retaining bolts are large enough to catch the light at normal zoom.
    bolts = np.hypot(along-.737,np.abs(across)-.205)
    tone = mix(tone, layer((31,48,59)), band(bolts,.014))
    tone = mix(tone, layer((111,131,140)), band(bolts,.0075))

    # Wind-scoured rime gathers at the shoulder and in a few exposed seams.
    wind = .54*x+.84*z
    cross = .84*x-.54*z
    streak = np.sin(cross*82 + np.sin(wind*4)*1.8 + .6*noise)
    frost = np.clip((r-.61)*1.8,0,.62) * np.clip(.25+.55*noise+.45*streak,0,1)
    tone = mix(tone,layer((141,166,177),grain*3),frost*.68)
    tone = mix(tone,layer((83,107,120),noise*3),band(r-.985,.014))

    # Six short ceramic inlays mark the capture boundary on the dark rim.
    arc = np.mod(angle+np.pi/6,np.pi/3)-np.pi/6
    end = np.maximum(abs(arc)-.112,0)*.92
    insert = np.hypot(r-.924,end)
    tone = mix(tone,layer((34,53,64),noise*2),band(insert,.031))
    tone = mix(tone,layer((163,193,201),noise*3),band(insert,.0165))
    # Keep a mip guard around the disk and avoid storing grain in empty pixels.
    return np.where((r < 1.05)[...,None],tone,(62,85,101))


def art(name, tint, texture):
    photo = Image.open(ROOT / texture).convert('L').resize((SIZE, SIZE))
    raw = np.asarray(photo, dtype=float)
    noise = (raw - raw.mean()) / max(raw.std(), 4)
    tone = layer(tint, np.clip(noise, -2, 2)*8 + grain*2)
    u, v = x, z
    edge = 1-r
    opacity = 1.0
    # One texel of fractional coverage across radial edges and arc ends.
    texels = SIZE / 4
    rim = np.clip(np.minimum(1-r, r-.958)*texels + .5, 0, 1)
    sector_angle = np.mod(angle + np.pi/6, np.pi/3) - np.pi/6
    tip_distance = r * np.sin(np.arccos(.38)/6 - abs(sector_angle))
    arcs = rim * np.clip(tip_distance*texels + .5, 0, 1)
    if name == 'Highland':
        u, v = .92*x+.39*z, -.39*x+.92*z
        # Overlapping beds break off at different distances along the slope.
        bedding = v + .045*np.sin(3*u) + .014*noise
        edge = 1.02-r + .048*np.sin(9*angle) + noise*.024
        for offset, start, end, thickness in [
            (-.51,-1.13,.89,.16), (-.30,-1.61,1.22,.19),
            (-.07,-1.94,1.45,.17), (.13,-1.43,1.81,.15),
            (.32,-1.71,1.20,.14), (.50,-.94,1.46,.13)]:
            along = np.minimum(u-start,end-u)
            tip = np.clip(along/.40,0,1)
            bed = np.minimum(along,thickness*(.18+.82*tip)-abs(bedding-offset))
            edge = np.maximum(edge,bed)
        opacity = np.maximum(np.clip((edge+.045+noise*.025)/.14,0,1),arcs)
        # Long fractured sheets of slate follow a common bedding direction.
        sx, sz = u*2.8+.08*noise, v*8+.14*np.sin(4*u)+.05*noise
        ix, iz = np.floor(sx), np.floor(sz)
        nearest, second = np.full(r.shape, 10.), np.full(r.shape, 10.)
        slab = np.zeros(r.shape)
        for dx in (-1,0,1):
            for dz in (-1,0,1):
                gx, gz = ix+dx, iz+dz
                h = np.sin(gx*31.72+gz*11.37)
                px = gx+.5+.35*h
                pz = gz+.5+.34*np.cos(gx*17.2-gz*37.9)
                distance = (px-sx)**2+(pz-sz)**2
                slab = np.where(distance<nearest,h,slab)
                second = np.minimum(second,np.maximum(nearest,distance))
                nearest = np.minimum(nearest,distance)
        crack = second-nearest
        tone += (slab*14)[:,:,None]
        tone = mix(tone, layer((67,65,53),noise*3), np.clip((.11-crack)/.09,0,1))
        tone += ((crack>.11)&(crack<.17))[:,:,None]*7
    elif name == 'Observatory':
        # Survey marks divide the original capture radius into six sectors.
        tone += (6*np.cos(3*angle) * np.clip(r/.4,0,1))[...,None]
        joint = np.minimum(abs(np.sin(3*angle))*r, abs(r-.49))
        tone = mix(tone,layer((78,79,80),noise*4), np.clip((.015-joint)/.012,0,1))
        footing = np.maximum(abs(x),abs(z))+.40*np.minimum(abs(x),abs(z))
        tone = mix(tone,layer((96,100,101),noise*4),footing<.32)
        tone = mix(tone,layer((161,148,126),noise*4),(footing<.32)&(footing>.29))
        tone = mix(tone,layer((128,125,122),noise*6),rim)
    elif name == 'Nereida':
        tone = nereida_deck(tone, noise, texels)
    elif name == 'Meridian':
        # The painting spans four capture radii; r == 1 is the gameplay boundary.
        # Six concrete sectors meet a bronze rim. The inlays sit inside that rim.
        sector = np.floor((angle + np.pi) / (np.pi/3))
        tone += (3*np.cos(sector*2.1))[...,None]
        joint = r * abs(np.sin(3*angle))
        tone = mix(tone,layer((111,98,83),noise*2),np.clip((.010-joint)*texels,0,1))
        rim_width = np.clip((r-.943)*texels+.5,0,1)
        tone = mix(tone,layer((103,80,56),noise*4+grain*2),rim_width)
        # Rounded ends on the pale ceramic inserts.
        arc_tip = np.maximum(abs(sector_angle)-.185,0)*.918
        insert = np.hypot(r-.918,arc_tip)
        tone = mix(tone,layer((224,207,173),noise*3),np.clip((.026-insert)*texels+.5,0,1))
    elif name == 'Foundry':
        deck = 1.08-r
        ash = np.clip((.21-deck+.11*np.sin(7*x+4*z)+noise*.07)/.38,0,1)
        cable_axis = abs(z-.17*np.tanh(5*(x+1.44)))
        cable = np.minimum(np.minimum(x+1.94,-x-.91), .077-cable_axis)
        edge = np.maximum(deck,cable)
        # Two sheaths disappear under slag at the outer end of the trench.
        burial = np.clip((x+1.90+.055*noise)/.26,0,1)
        opacity = np.maximum(np.clip(deck/.07+.5,0,1)*(1-ash*.93),
                             np.clip(cable/.014+.5,0,1)*burial)
        opacity = np.maximum(opacity,arcs)
    elif name == 'City':
        hexagon = np.maximum(abs(z), abs(x)*np.sqrt(3)/2+abs(z)/2)
        edge = 1-hexagon
        radial = np.mod(angle-np.pi/2+np.pi/3,2*np.pi/3)-np.pi/3
        along, across = r*np.cos(radial), abs(r*np.sin(radial))
        approach = np.minimum(np.minimum(along-.92,1.59-along),.116-across)
        edge = np.maximum(edge,approach)
        sector = np.floor((angle+np.pi)/(np.pi/3))*np.pi/3
        u,v = x*np.cos(sector)+z*np.sin(sector), -x*np.sin(sector)+z*np.cos(sector)
    if name in ('Foundry','City'):
        width, height = {'Foundry':(.47,.42),'City':(.14,.093)}[name]
        row = np.floor(v/height)
        a = u/width + (row*.5 if name == 'City' else 0)
        b = v/height
        seam = np.minimum(abs(a-np.round(a))*width, abs(b-np.round(b))*height)
        tone += (5*np.sin(np.floor(a)*13 + row*7))[...,None]
        tone *= (1-.35*np.clip((.011-seam)/.009,0,1))[...,None]
        if name == 'City':
            grate = layer((48,61,71),noise*3+12*np.cos(along*220))
            grate = mix(grate,layer((100,174,183)), (across>.088)&(across<.103)&(np.cos(along*19)>.1))
            tone = mix(tone,grate,(approach>0)&(hexagon>1))
        if name=='Foundry':
            tone = mix(tone,layer((70,60,50),noise*10),ash*.75)
            seam_shadow = np.clip((.028-seam)/.028,0,1)
            tone *= (1-.30*seam_shadow)[:,:,None]
            trench = (cable>0)&(x<-.98)
            tone = mix(tone,layer((45,39,36),noise*4),trench)
            sheath = np.exp(-((cable_axis-.039)/.015)**2)
            tone += (sheath*trench)[:,:,None]*np.array((72,54,35))
            # Flanged feed-through where the buried pair enters the steel floor.
            socket = np.maximum(abs(x+1.015)-.09,abs(z-.17)-.14)
            tone = mix(tone,layer((64,64,61),noise*4),socket<0)
            lip = (socket<0)&(socket>-.022)
            tone = mix(tone,layer((145,130,100),noise*4),lip)
            stud = np.hypot(abs(a-np.floor(a)-.11)*width,abs(b-np.floor(b)-.12)*height)
            tone = mix(tone,layer((146,137,122),noise*2),(stud<.015)&(x>-1.1))
    if name == 'Basin':
        sector = np.floor((angle+.1*np.sin(4*r)+np.pi)/(np.pi/3))
        seam = abs(np.sin(3*(angle+.1*np.sin(4*r)+noise*.012)))*r
        tone += (9*np.cos(sector*4))[...,None]
        tone = mix(tone,layer((82,72,63),noise*5),np.clip((.027-seam)/.014,0,1))
        tone = mix(tone,layer((105,59,66),noise*7),r>.92)
        fan = np.minimum(np.minimum(-x-.94,1.54+x), .08+.40*(1.55+x)-abs(z))
        fan += .05*noise
        edge = np.maximum(edge,fan)
        tone = mix(tone,layer((151,133,120),noise*17+grain*6),r>1)
    elif name not in ('Test','Meridian','Nereida'):
        color = {'Foundry':(205,155,71),'Highland':(172,161,125),'City':(174,196,205),
                 'Observatory':(188,173,143),'Crossings':(202,188,153)}[name]
        tone = mix(tone,layer(color,noise*4),1. if name == 'Crossings' else arcs)
    feather = .095 if name in ('Highland','Crossings') else .01
    alpha = np.clip(edge/feather+.5,0,1)*opacity
    if name in ('Meridian','Nereida'):
        alpha = np.clip((1-r)*texels+.5,0,1)
    elif name == 'Crossings':
        # Only paint the marks. Both approaches show the underlying road.
        alpha = arcs
    elif name in ('Highland','Foundry'):
        alpha = np.maximum(alpha, arcs)
    rgba = np.dstack((np.clip(tone,0,255),alpha*255)).astype('uint8')
    Image.fromarray(rgba).save(ROOT / 'RelayPaving' / (name+'.png'))


if __name__ == '__main__':
    for style, tint, texture in [
        ('Highland',(113,115,98),'MossHighlandArt/RockyMoss.png'),
        ('Meridian',(160,146,128),'Environment/NaturalFrontier/Concrete.png'),
        ('Nereida',(62,85,101),'Environment/NaturalFrontier/Steel.png'),
        ('Foundry',(100,89,78),'Environment/NaturalFrontier/Steel.png'),
        ('City',(68,84,100),'Environment/NaturalFrontier/Concrete.png'),
        ('Basin',(176,161,148),'Environment/NaturalFrontier/Rock.png'),
        ('Observatory',(150,150,148),'Environment/NaturalFrontier/Concrete.png'),
        ('Test',(165,161,144),'Environment/NaturalFrontier/Concrete.png'),
        ('Crossings',(147,138,119),'Environment/NaturalFrontier/Concrete.png')]:
        art(style,tint,texture)

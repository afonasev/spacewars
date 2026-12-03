"""Generate three seamless blue-ice albedos for Nereida (NumPy and Pillow)."""
from pathlib import Path
import numpy as np
from PIL import Image

SIZE = 1024
OUTPUT = Path(__file__).resolve().parents[1] / "unity/Assets/Spacewars/Content/Resources/Environment/Nereida"


def noise(rng, u, v, cols, rows):
    grid = rng.random((rows, cols))
    x, y = u * cols, v * rows
    i, j = np.floor(x).astype(int), np.floor(y).astype(int)
    a, b = x - i, y - j
    a, b = a*a*(3-2*a), b*b*(3-2*b)
    upper = (1-a)*grid[j % rows, i % cols] + a*grid[j % rows, (i+1) % cols]
    lower = (1-a)*grid[(j+1) % rows, i % cols] + a*grid[(j+1) % rows, (i+1) % cols]
    return upper*(1-b) + lower*b


def albedo(seed):
    rng = np.random.default_rng(seed)
    y, x = np.indices((SIZE, SIZE)) / SIZE
    u = x + .036*noise(rng, x, y, 4, 5) + .003*noise(rng, x, y, 48, 40)
    v = y + .021*noise(rng, x, y, 6, 3)
    nearest = np.full(x.shape, np.inf)
    second = nearest.copy()
    for px, py in rng.random((13, 2)):
        dx = (u - px + .5) % 1 - .5
        dy = (v - py + .5) % 1 - .5
        d = np.hypot(dx + .28*dy, dy*1.35)
        second = np.minimum(second, np.maximum(nearest, d))
        nearest = np.minimum(nearest, d)
    seam = second-nearest
    exposure = noise(rng, x, y, 8, 6)
    veins = np.exp(-seam/.0028) * (.2+.8*exposure)
    haze = np.exp(-seam/.019) * exposure
    wind = noise(rng, x+y, y, 18, 110)
    air = noise(rng, x, y, 5, 6)
    # Wind-polished surfaces carry fine oblique scoring and trapped air lenses.
    # Integer shears and wrapped lattice indices keep all layers seamless.
    scours = noise(rng, x+y+.015*air, y-x, 6, 196)
    scours += .55*noise(rng, x+y, y-x+.009*wind, 11, 480)
    cloudy = noise(rng, u, v, 13, 16)*.50 + noise(rng, u, v, 38, 42)*.32
    cloudy += noise(rng, u, v, 95, 78)*.18
    splinters = np.exp(-np.abs(noise(rng, u+v, v, 12, 72)-.51)/.029)
    splinters *= np.maximum(0, noise(rng, x, y, 7, 11)-.39)
    lenses = np.zeros(x.shape)
    for _ in range(90):
        px, py = rng.random(2)
        radius = rng.uniform(.002, .010)
        dx, dy = (x-px+.5) % 1-.5, (y-py+.5) % 1-.5
        d2 = ((dx+.85*dy)**2 + (dy*2.7)**2) / radius**2
        lenses += np.exp(-d2*2)*(.3+.7*exposure)
    value = 49 + 30*air + 18*wind + 42*cloudy + 22*scours
    value += 68*veins + 31*haze + 48*splinters + 48*lenses + rng.normal(0, 3, x.shape)
    rgb = np.stack((value*.80, value*1.02, value*1.12), axis=-1).clip(0,255).astype('uint8')
    return Image.fromarray(rgb)


if __name__ == "__main__":
    OUTPUT.mkdir(parents=True, exist_ok=True)
    for seed, suffix in [(913, ""), (163, "-b"), (824, "-c")]:
        texture = albedo(seed)
        texture.save(OUTPUT / ("ShelfIce" + suffix + ".png"))
        srgb = np.asarray(texture) / 255
        linear = np.where(srgb <= .04045, srgb/12.92, ((srgb+.055)/1.055)**2.4)
        print(suffix, (linear @ [.2126, .7152, .0722]).mean())

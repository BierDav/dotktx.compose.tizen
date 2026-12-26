#!/usr/bin/env python3
"""make-posters.py <directory>: 40 made-up film posters, 500x750 JPEG like TMDB's w500, for kotlin/PerfScene.

The scroll test decodes them, so its results only compare if the files are the same. CI therefore takes them from the
release ci-clr-scene-deps-<Compose build> and does not run this. Needs Pillow and numpy.
"""
import pathlib, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H = 500, 750
out = pathlib.Path(sys.argv[1]); out.mkdir(parents=True, exist_ok=True)
for n in range(40):
    r = np.random.default_rng(1000 + n)
    a, b = r.integers(20, 235, (2, 3))
    t = np.linspace(0, 1, H)[:, None, None]
    image = Image.fromarray(np.broadcast_to(a * (1 - t) + b * t, (H, W, 3)).astype("uint8").copy())
    draw = ImageDraw.Draw(image)
    for _ in range(14):
        x, y, s = r.integers(-80, W), r.integers(-80, H), r.integers(40, 260)
        color = tuple(int(c) for c in r.integers(0, 255, 3))
        (draw.ellipse if r.random() < .6 else draw.rectangle)([x, y, x + s, y + s], fill=color)
    image = image.filter(ImageFilter.GaussianBlur(3))
    # A photo's grain, so that the files are as large as real posters.
    grain = np.asarray(Image.fromarray(r.normal(128, 40, (H // 2, W // 2)).clip(0, 255).astype("uint8")).resize((W, H), Image.BICUBIC), dtype=float) - 128
    pixels = np.asarray(image, dtype=float) + grain[..., None] * .45
    image = Image.fromarray(pixels.clip(0, 255).astype("uint8"))
    ImageDraw.Draw(image).text((30, H - 110), f"No. {n + 1}", fill="white", font_size=72, stroke_width=3, stroke_fill="black")
    image.save(out / f"poster-{n:02}.jpg", quality=85)
sizes = [f.stat().st_size for f in out.glob("*.jpg")]
print(len(sizes), "files,", sum(sizes) // len(sizes) // 1024, "KB on average,", sum(sizes) // 1024, "KB together")

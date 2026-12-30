"""Packs the ground photos into the two images the terrain shader reads.

Usage: python pack_textures.py <folder with <name>_albedo.jpg, _normal.jpg, _arm.jpg, _height.jpg> <output folder>

ground_color.webp:  RGB = color, A = height          (8 layers stacked top to bottom)
ground_detail.webp: RG = normal, B = roughness, A = ambient occlusion
"""
import sys

from PIL import Image

LAYERS = ["grass", "green", "rock", "cliff", "snow", "sand", "asphalt", "forest"]
# File names as downloaded, where they differ from the layer names.
FILES = {"green": "dirt"}
SIZE = 1024


def main(source: str, target: str) -> None:
    color = Image.new("RGBA", (SIZE, SIZE * len(LAYERS)))
    detail = Image.new("RGBA", (SIZE, SIZE * len(LAYERS)))
    for i, layer in enumerate(LAYERS):
        def load(kind: str, mode: str) -> Image.Image:
            return Image.open(f"{source}/{FILES.get(layer, layer)}_{kind}.jpg").convert(mode).resize((SIZE, SIZE))

        r, g, b = load("albedo", "RGB").split()
        color.paste(Image.merge("RGBA", (r, g, b, load("height", "L"))), (0, i * SIZE))
        nx, ny, _ = load("normal", "RGB").split()
        ao, rough, _ = load("arm", "RGB").split()
        detail.paste(Image.merge("RGBA", (nx, ny, rough, ao)), (0, i * SIZE))
    color.save(f"{target}/ground_color.webp", quality=90, method=5, alpha_quality=90, exact=True)
    detail.save(f"{target}/ground_detail.webp", lossless=True, quality=60, method=4, exact=True)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

# SPDX-License-Identifier: AGPL-3.0-only
# Usage: test-strips.py <folder> generate, then test-strips.ps1 <exe> <folder> new,
# then test-strips.py <folder> verify. Requires Pillow.
from pathlib import Path
import sys
from PIL import Image, ImageChops

root = Path(sys.argv[1])
if sys.argv[2] not in ('generate', 'verify'):
    raise ValueError('Expected generate or verify')
for mode in ('RGB', 'RGBA', 'L'):
    source = root / (mode + '.png')
    if sys.argv[2] == 'generate':
        im = Image.new(mode, (4801, 3337))
        for y in range(im.height):
            c = (y % 256, y * 3 % 256, 255 - y % 256, y % 256)
            im.paste(c[:len(mode)] if mode != 'L' else c[0], (0, y, im.width, y + 1))
        with source.open('xb') as f:
            im.save(f, 'PNG')
        continue
    for fmt in ('png', 'tif'):
        with Image.open(source) as a, Image.open(root / ('new-' + mode + '.' + fmt)) as b:
            assert a.size == b.size and a.mode == b.mode
            assert all(abs(dpi - 300) < .1 for dpi in b.info['dpi'])
            if fmt == 'tif':
                assert len(b.tag_v2[273]) > 1
            # Check every channel even for fully transparent pixels.
            for band in ImageChops.difference(a, b).split():
                assert band.getextrema() == (0, 0)
            print('PASS', mode, fmt, a.size, b.info['dpi'])

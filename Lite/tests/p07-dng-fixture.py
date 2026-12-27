# Synthetic local Bayer DNG fixture; not a photographic quality test.
import sys
import numpy as np
import tifffile
w, h = 128, 96
y, x = np.mgrid[:h, :w]
pixels = (1024 + 24*x + 16*y).astype(np.uint16)
tags = [
    (271, 's', 0, 'Forge', False),
    (272, 's', 0, 'Synthetic Bayer', False),
    (33421, 'H', 2, (2, 2), False),
    (33422, 'B', 4, (0, 1, 1, 2), False),
    (50706, 'B', 4, (1, 4, 0, 0), False),
    (50707, 'B', 4, (1, 1, 0, 0), False),
    (50708, 's', 0, 'Forge Synthetic Bayer', False),
    (50710, 'B', 3, (0, 1, 2), False),
    (50711, 'H', 1, 1, False),
    (50714, 'H', 1, 0, False),
    (50717, 'I', 1, 4095, False),
    (50721, '2i', 9, (1,1,0,1,0,1,0,1,1,1,0,1,0,1,0,1,1,1), False),
    (50728, '2I', 3, (1,1,1,1,1,1), False),
    (50778, 'H', 1, 21, False),
    (50829, 'I', 4, (0,0,h,w), False),
]
tifffile.imwrite(sys.argv[1], pixels, photometric=32803, metadata=None, extratags=tags)

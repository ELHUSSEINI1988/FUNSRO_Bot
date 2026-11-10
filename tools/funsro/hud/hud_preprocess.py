"""Fixed HUD ROI preprocessing for the existing WinRT OCR, not a number recognizer.

The sign is verified separately from the current native pixels. OCR still reads
all digits. No expected coordinate, previous sign, or bot position is an input.
"""
import json
import sys
from pathlib import Path
from PIL import Image, ImageOps

ROI = (1164, 54, 1274, 66)


def components(mask):
    remaining = {(x, y) for y in range(mask.height) for x in range(mask.width)
                 if mask.getpixel((x, y))}
    result = []
    while remaining:
        todo = [remaining.pop()]
        found = set(todo)
        while todo:
            x, y = todo.pop()
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    q = (x + dx, y + dy)
                    if q in remaining:
                        remaining.remove(q)
                        found.add(q)
                        todo.append(q)
        result.append(found)
    return result


def prepare(path, prefix):
    frame = Image.open(path)
    if frame.size != (1282, 987):
        raise ValueError('Unsupported native window geometry')
    gray = frame.convert('L').crop(ROI)
    mask = gray.point(lambda p: 255 if p > 160 else 0)
    groups = components(mask)
    signs = {}
    for name, colon_lo, colon_hi in [('x', 8, 17), ('y', 65, 82)]:
        # Anchor sign position to the CURRENT label colon, not string length or
        # the previous coordinate. This also handles wider four-digit Y text.
        dots = {(next(iter(c))) for c in groups if len(c) == 1}
        colons = [x for x in range(colon_lo, colon_hi + 1)
                  if (x, 4) in dots and (x, 10) in dots]
        if len(colons) != 1:
            raise ValueError('Unclear/ambiguous axis colon')
        colon = colons[0]
        lo, hi = colon + 1, colon + 4
        candidates = []
        for pixels in groups:
            xs, ys = zip(*pixels)
            left, right, top, bottom = min(xs), max(xs), min(ys), max(ys)
            width, height = right - left + 1, bottom - top + 1
            if lo <= left <= hi and 2 <= width <= 5 and height <= 2 and 5 <= top <= 8:
                candidates.append(pixels)
        if len(candidates) > 1:
            raise ValueError('Ambiguous sign components')
        if candidates:
            pixels = candidates[0]
            # Weak gray traces must never become an invented negative sign.
            if len(pixels) < 3 or min(gray.getpixel(q) for q in pixels) < 185:
                raise ValueError('Weak minus requires rejection')
            xs = [p[0] for p in pixels]
            signs[name] = 'negative'
        else:
            # Positive requires a full-height first digit in the sign position;
            # a missing/blurred minus followed by digits farther right is UNKNOWN.
            digits = []
            for pixels in groups:
                xs, ys = zip(*pixels)
                positive_lo, positive_hi = colon + 1, colon + 5
                if positive_lo <= min(xs) <= positive_hi and max(ys) - min(ys) >= 6:
                    digits.append(pixels)
            if len(digits) != 1:
                raise ValueError('Missing/unclear sign or first digit')
            signs[name] = 'positive'
    for scale in (4, 6):
        enlarged = gray.resize((110 * scale, 12 * scale), Image.Resampling.LANCZOS)
        enlarged = enlarged.point(lambda p: 0 if p > 160 else 255)
        ImageOps.expand(enlarged, border=32, fill=255).save(f'{prefix}-{scale}.png')
    metadata = {'signs': signs, 'source': str(path), 'sourceSignOnly': True}
    Path(f'{prefix}-signs.json').write_text(json.dumps(metadata), encoding='utf-8')
    return metadata


if __name__ == '__main__':
    print(json.dumps(prepare(sys.argv[1], sys.argv[2])))

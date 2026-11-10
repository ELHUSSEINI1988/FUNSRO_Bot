import json
import subprocess
from pathlib import Path
from PIL import Image, ImageFilter
from hud_preprocess import prepare, ROI
from hud_decode import consensus, decode, temporal, stopped_server_check

ROOT = Path(__file__).resolve().parents[3] / 'artifacts' / 'HudAutoObservation'
OCR = ROOT.parent / 'ClientHudFeasibility' / 'SampleOcr.exe'
OUT = ROOT / 'sign-regression'
OUT.mkdir(exist_ok=True)
results = []


def check(name, action):
    action()
    results.append({'name': name, 'pass': True})
    print('PASS', name)


def rejects(action):
    try:
        action()
    except ValueError:
        return
    raise AssertionError('Invalid observation accepted')


def read(path, name):
    prefix = OUT / name
    meta = prepare(path, prefix)
    texts = [subprocess.check_output([str(OCR), str(prefix) + f'-{z}.png'],
                                    text=True).strip() for z in (4, 6)]
    value = consensus(texts, meta['signs'])
    (OUT / f'{name}-result.json').write_text(json.dumps({'texts': texts, 'meta': meta, 'value': value}), encoding='utf-8')
    return value


negative = {'x': -8684, 'y': -783}
check('Real native negative HUD before movement', lambda: (
    read(ROOT / 'frame-1.jpg', 'negative-before') == {'x': -8680, 'y': -764}) or
    (_ for _ in ()).throw(AssertionError('Wrong native before coordinates')))
check('Real failure image: Y sign from current pixels, digits from both OCR scales', lambda: (
    read(ROOT / 'frame-9.jpg', 'real-failure') == negative) or
    (_ for _ in ()).throw(AssertionError('Wrong real failure coordinates')))

# Positive fixtures are explicitly synthetic: retain actual native digit pixels,
# remove the minus and shift numbers into the native positive first-digit slot.
native = Image.open(ROOT / 'frame-9.jpg').convert('RGB')
roi = native.crop(ROI)
positive = roi.copy()
positive.paste((30, 30, 30), (13, 0, 50, 12))
positive.paste(roi.crop((18, 0, 44, 12)), (13, 0))
positive.paste((30, 30, 30), (75, 0, 104, 12))
positive.paste(roi.crop((80, 0, 99, 12)), (75, 0))
image = native.copy()
image.paste(positive, ROI[:2])
positive_path = OUT / 'positive-derived.png'
image.save(positive_path)
def positive_case():
    meta = prepare(positive_path, OUT / 'positive')
    assert meta['signs'] == {'x': 'positive', 'y': 'positive'}
    texts = [subprocess.check_output([str(OCR), str(OUT / 'positive') + f'-{z}.png'],
                                    text=True).strip() for z in (4, 6)]
    try:
        value = consensus(texts, meta['signs'])
    except ValueError:
        value = {'rejected': True}
    assert value == {'x': 8684, 'y': 783} or value == {'rejected': True}
    (OUT / 'positive-result.json').write_text(json.dumps({'texts': texts, 'meta': meta, 'value': value}), encoding='utf-8')
check('Positive native-digit fixture is positive or rejected, never silently negative', positive_case)
check('Explicit positive OCR with positive pixel evidence stays positive', lambda: (
    decode('x:8684 Y:783', {'x': 'positive', 'y': 'positive'}) == {'x': 8684, 'y': 783}) or
    (_ for _ in ()).throw(AssertionError('Positive sign classification failed')))

wide = native.copy()
wide_roi = roi.copy()
wide_roi.paste((30, 30, 30), (60, 0, 110, 12))
wide_roi.paste(roi.crop((65, 0, 80, 12)), (62, 0))
wide_roi.paste(roi.crop((80, 0, 85, 12)), (77, 0))
wide_roi.paste(roi.crop((80, 0, 99, 12)), (84, 0))
wide.paste(wide_roi, ROI[:2])
wide.save(OUT / 'wide-y.png')
check('Shifted four-digit Y label keeps pixel-derived negative sign', lambda: (
    prepare(OUT / 'wide-y.png', OUT / 'wide-y-output')['signs']['y'] == 'negative') or
    (_ for _ in ()).throw(AssertionError('Wider text lost its negative sign')))
for x in range(72, 75):
    wide.putpixel((ROI[0] + x, ROI[1] + 7), (140, 140, 140))
wide.save(OUT / 'weak-wide-y.png')
check('Weak four-digit Y minus cannot become positive', lambda: rejects(lambda: prepare(OUT / 'weak-wide-y.png', OUT / 'weak-wide-output')))

for axis, xs in [('x', range(13, 16)), ('y', range(75, 78))]:
    weak = native.copy()
    for x in xs:
        weak.putpixel((ROI[0] + x, ROI[1] + 7), (140, 140, 140))
    path = OUT / f'weak-{axis}.png'
    weak.save(path)
    check(f'Weak {axis} minus rejects instead of becoming positive',
          lambda path=path, axis=axis: rejects(lambda: prepare(path, OUT / ('weak-output-' + axis))))

unclear = native.copy()
unclear.paste(roi.filter(ImageFilter.GaussianBlur(2)), ROI[:2])
unclear.save(OUT / 'unclear.png')
check('Unclear HUD rejects', lambda: rejects(lambda: read(OUT / 'unclear.png', 'unclear-output')))
check('Ambiguous digit D is never replaced with 0', lambda: rejects(lambda: decode('x:-868D Y:-783', {'x': 'negative', 'y': 'negative'})))
check('Negative OCR cannot override positive source pixels', lambda: rejects(lambda: decode('x:-8684 Y:-783', {'x': 'positive', 'y': 'positive'})))
check('Underscore alone cannot invent a source minus', lambda: rejects(lambda: decode('x:-8684 Y:_783', {'x': 'negative', 'y': 'unknown'})))
check('Conflicting OCR scales reject even if one value looks close', lambda: rejects(lambda: consensus(['x:-8684 Y:-783', 'x:-8683 Y:-783'], {'x': 'negative', 'y': 'negative'})))
check('Actual movement frame pair rejects as stationary consensus', lambda: rejects(lambda: temporal({'x': -8680, 'y': -764}, negative)))
check('Current stopped server fix conflict rejects', lambda: rejects(lambda: stopped_server_check(negative, {'Origin': 'B023StopPosition', 'Tick': 1000, 'x': -9000, 'y': -2000}, 900, 1100)))
check('Intermediate B021 source is not promoted to final arrival', lambda: (
    stopped_server_check(negative, {'Origin': 'B021Source', 'Tick': 1000, 'x': -8680, 'y': -764}, 900, 1100) == 'no_current_final_server_fix') or
    (_ for _ in ()).throw(AssertionError('Wrong evidence classification')))
changed = native.resize((1280, 960))
changed.save(OUT / 'unsupported-size.png')
check('Unsupported window geometry rejects', lambda: rejects(lambda: prepare(OUT / 'unsupported-size.png', OUT / 'size-output')))
(OUT / 'results.json').write_text(json.dumps({'checks': len(results), 'results': results,
    'positiveEvidence': 'synthetic fixture derived from native digit pixels; not live positive-region validation'}), encoding='utf-8')
print(f'PASS {len(results)}/{len(results)} focused checks; no live input')

"""Validate existing OCR digits against independently inspected sign pixels."""
import json
import math
import re
import sys

TEXT = re.compile(r'^\s*[xX]\s*:\s*([-_+]?)\s*(\d{1,5})\s+[yY]\s*:\s*([-_+]?)\s*(\d{1,5})\s*$')


def decode(text, signs):
    match = TEXT.fullmatch(text)
    if not match:
        raise ValueError('Missing label or uncertain digit; no substitution')
    result = {}
    for axis, token, digits in [('x', *match.groups()[:2]), ('y', *match.groups()[2:])]:
        sign = signs.get(axis)
        if sign == 'negative':
            if token == '+':
                raise ValueError('OCR sign contradicts source pixels')
            # '-' / '_' / absent OCR token NEVER supplies the sign here.
            # A strong three-pixel source minus component does, in this frame.
            result[axis] = -int(digits)
        elif sign == 'positive' and token == '':
            result[axis] = int(digits)
        else:
            raise ValueError('Unknown/contradictory source sign')
    if not (-25920 <= result['x'] < 23232 and -17664 <= result['y'] < 6912):
        raise ValueError('Outside native world coordinate limits')
    return result


def consensus(texts, signs):
    values = [decode(text, signs) for text in texts]
    if len(values) != 2 or values[0] != values[1]:
        raise ValueError('Independent scale digits disagree')
    return values[0]


def temporal(first, second):
    if first != second:
        raise ValueError('Coordinates changed between stationary observations')
    return second


def stopped_server_check(hud, source, run_start, run_end):
    if (source and source.get('Origin') == 'B023StopPosition'
            and run_start <= source['Tick'] <= run_end
            and run_end - source['Tick'] <= 3000):
        if math.hypot(hud['x'] - source['x'], hud['y'] - source['y']) > 2.2:
            raise ValueError('HUD conflicts with current stopped server fix')
        return 'agrees_with_stopped_server_fix'
    return 'no_current_final_server_fix'


if __name__ == '__main__':
    if sys.argv[1] == '--server-check':
        value = json.loads(sys.argv[2])
        print(stopped_server_check(value['hud'], value.get('server'), value['start'], value['end']))
        sys.exit(0)
    signs = json.loads(open(sys.argv[1], encoding='utf-8').read())['signs']
    print(json.dumps(consensus(sys.argv[2:], signs)))

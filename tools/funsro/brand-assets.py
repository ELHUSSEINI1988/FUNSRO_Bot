"""Original editable SVG and reproducible vector-derived PNG/ICO; no third-party logos."""
from pathlib import Path
from PIL import Image, ImageDraw
root = Path(__file__).resolve().parents[2]
folder = root / 'branding'
folder.mkdir(exist_ok=True)
shield = [(44,22),(128,8),(212,22),(212,122),(198,170),(168,208),(128,240),(88,208),(58,170),(44,122)]
letter = [(91,63),(170,63),(170,85),(116,85),(116,108),(158,108),(158,130),(116,130),(116,176),(91,176)]
svg = '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">'
svg += '<title>FunSRO Bot original shield</title>'
for points, fill in [(shield,'#14243b'),(letter,'#e5bd62')]:
    svg += '<polygon points="'+' '.join(f'{x},{y}' for x,y in points)+'" fill="'+fill+'"/>'
svg += '<path d="M162 167h19v19h-19z" fill="#35c9bb"/><circle cx="190" cy="159" r="5" fill="#35c9bb"/></svg>'
(folder/'funsro.svg').write_text(svg, encoding='utf-8')
image = Image.new('RGBA',(1024,1024))
draw = ImageDraw.Draw(image)
for points, color in [(shield,'#14243b'),(letter,'#e5bd62')]:
    draw.polygon([(x*4,y*4) for x,y in points], fill=color)
draw.rectangle((648,668,724,744),fill='#35c9bb')
draw.ellipse((740,616,780,656),fill='#35c9bb')
for size in (16,24,32,48,64,128,256,512):
    image.resize((size,size),Image.Resampling.LANCZOS).save(folder/f'funsro-{size}.png')
image.resize((256,256),Image.Resampling.LANCZOS).save(folder/'funsro.ico',sizes=[(s,s) for s in (16,24,32,48,64,128,256)])
# Historical concept only. Apply-BrandKit.ps1 owns application assets now.

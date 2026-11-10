"""Generate the Arabic user book from reviewed product instructions, without account data."""
from pathlib import Path
import sys, json, html
root = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(root / 'artifacts/GuideDependencies'))
from reportlab.pdfgen import canvas
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib.colors import HexColor
from reportlab.lib.pagesizes import A4
import arabic_reshaper
from bidi.algorithm import get_display

data = json.loads((root/'docs/funsro/USER_GUIDE_AR.json').read_text(encoding='utf-8'))
out = root/'output/pdf'; out.mkdir(parents=True, exist_ok=True)
pdfmetrics.registerFont(TTFont('Arabic', 'C:/Windows/Fonts/arial.ttf'))
pdfmetrics.registerFont(TTFont('ArabicBold', 'C:/Windows/Fonts/arialbd.ttf'))
def visual(text): return get_display(arabic_reshaper.reshape(text))
navy, gold = HexColor('#101d35'), HexColor('#bd934b')
path = out/'FunSRO_Bot_User_Guide_AR.pdf'
c = canvas.Canvas(str(path), pagesize=A4); c.setTitle(data['title']); c.setAuthor('FunSRO Bot')
w,h=A4
def line(text,y,size=12,bold=False,color=navy):
    c.setFillColor(color); c.setFont('ArabicBold' if bold else 'Arabic',size); c.drawRightString(w-48,y,visual(text))
def paragraph(text,y):
    words=text.split(); row=''
    for word in words:
        test=(row+' '+word).strip()
        if pdfmetrics.stringWidth(visual(test),'Arabic',12)>w-96:
            line(row,y); y-=22; row=word
        else: row=test
    if row: line(row,y); y-=22
    return y-12
def footer(page):
    c.setStrokeColor(gold); c.line(48,45,w-48,45); c.setFillColor(navy); c.setFont('Arabic',9)
    c.drawString(48,29,'FunSRO Bot | AGPL-3.0'); c.drawRightString(w-48,29,str(page))
c.setFillColor(navy);c.rect(0,0,w,h,fill=1,stroke=0);c.setStrokeColor(gold);c.rect(26,26,w-52,h-52,fill=0,stroke=1)
c.drawImage(str(root/'Dependencies/Branding/logo.png'),95,h-380,width=w-190,height=240,preserveAspectRatio=True,anchor='c',mask='auto')
line(data['title'],h-440,25,True,gold);line(data['version'],h-478,12,False,HexColor('#ffffff'))
line('التشغيل • التدريب • الملاحة • الحماية • التحديث',h-520,13,False,HexColor('#ffffff'))
line('دليل استخدام وبيان حدود المرشح — 31 أكتوبر 2026',90,11,False,gold);c.showPage()
for i, chapter in enumerate(data['chapters'],start=2):
    c.setFillColor(navy);c.rect(0,h-95,w,95,fill=1,stroke=0)
    line(chapter['title'],h-60,20,True,gold)
    y=h-130
    for text in chapter['text']: y=paragraph(text,y)
    if y<70: raise RuntimeError('Chapter exceeds page: '+chapter['title'])
    footer(i);c.showPage()
c.save()
body=''.join('<section><h2>'+html.escape(ch['title'])+'</h2>'+''.join('<p>'+html.escape(t)+'</p>' for t in ch['text'])+'</section>' for ch in data['chapters'])
(out/'FunSRO_Bot_User_Guide_AR.html').write_text('<!doctype html><html lang="ar" dir="rtl"><meta charset="utf-8"><title>'+data['title']+'</title><style>body{font:18px/1.9 Tahoma,Arial;margin:auto;max-width:960px;padding:32px;background:#f5f5f5;color:#101d35}h1,h2{color:#78531c}section{background:white;padding:28px;margin:22px 0;border-top:3px solid #bd934b}@media print{section{break-before:page}}</style><h1>'+data['title']+'</h1><p>'+data['version']+'</p>'+body+'</html>',encoding='utf-8')
(root/'docs/funsro/USER_GUIDE_AR.md').write_text('# '+data['title']+'\n\n'+data['version']+'\n\n'+'\n\n'.join('## '+ch['title']+'\n\n'+'\n\n'.join(ch['text']) for ch in data['chapters']),encoding='utf-8')
print(path)

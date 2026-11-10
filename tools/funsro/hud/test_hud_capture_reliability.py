"""Final bounded check of retained HUD frames; never logs in or sends movement."""
import hashlib
import json
import subprocess
from pathlib import Path
from PIL import Image, ImageStat
from hud_preprocess import prepare, ROI
from hud_decode import consensus, temporal
ROOT=Path(__file__).resolve().parents[3]
FRAMES=ROOT/'artifacts/HudAutoObservation'
OUT=FRAMES/'FinalCaptureAcceptance'
OUT.mkdir(exist_ok=True)
OCR=ROOT/'artifacts/ClientHudFeasibility/SampleOcr.exe'
results=[]
def pixels(name):
 p=FRAMES/name
 with Image.open(p) as im:
  gray=im.convert('L').crop(ROI)
  return {'file':name,'sha256':hashlib.sha256(p.read_bytes()).hexdigest(),'size':list(im.size),'roi':list(ROI),'extrema':gray.getextrema(),'mean':ImageStat.Stat(gray).mean[0]}
def read(name,label):
 meta=prepare(FRAMES/name,OUT/label)
 texts=[subprocess.check_output([str(OCR),str(OUT/f'{label}-{scale}.png')],text=True).strip() for scale in (4,6)]
 data={'frame':pixels(name),'signs':meta['signs'],'texts':texts}
 try:data['value']=consensus(texts,meta['signs'])
 except ValueError as e:data['rejected']=str(e)
 return data
black=pixels('signed-frame-1793738804981.jpg')
assert black['extrema'][1]==0
try:prepare(FRAMES/black['file'],OUT/'black')
except ValueError as e:results.append({'test':'Original black ROI rejected before OCR','pass':True,'reason':str(e),'frame':black})
else:raise AssertionError('Black frame accepted')
a=read('signed-frame-18.jpg','accepted-a');b=read('signed-frame-19.jpg','accepted-b')
assert a['frame']['sha256']!=b['frame']['sha256']
assert a['value']==b['value']=={'x':-8688,'y':-802}
assert temporal(a['value'],b['value'])==b['value']
results.append({'test':'Two distinct retained accepted captures: exact two-scale digit/sign agreement','pass':True,'samples':[a,b],'historicalOnly':True})
f=read('signed-frame-1793738804982.jpg','visible-failure')
assert f['signs']=={'x':'negative','y':'negative'} and 'rejected' in f and 'value' not in f
results.append({'test':'Visible native frame with uncertain digits rejected despite correct signs','pass':True,'sample':f})
assert all(v['frame']['size']==[1282,987] for v in (a,b,f))
results.append({'test':'Identical capture geometry/ROI: failure not a supported-size change','pass':True,'dpiIndependentlyProven':False})
report={'checks':len(results),'results':results,'offlineAcceptedHistoricalFramesOnly':True,'currentHudAccepted':False,'liveAcceptancePassed':False,'movementAllowed':False,'captureAlternativeProven':False,'decision':'FAIL HUD reliability acceptance: visible real frame cannot supply unambiguous digits at both scales. Stop OCR changes; no live navigation or Candidate.'}
(OUT/'results.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
for r in results:print('PASS',r['test'])
print('FINAL_ACCEPTANCE FAIL: current native HUD digit recognition not reliable; no inferred values, no live motion')

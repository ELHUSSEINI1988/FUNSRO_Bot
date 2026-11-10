from pathlib import Path
import re, json, sys
root = Path(__file__).resolve().parents[2]
def parse(path):
    text = path.read_text(encoding='utf-8-sig')
    pairs = re.findall(r'^([^=\n]+)="(.*?)"\s*(?=\n|$)',text,re.M|re.S)
    return {k.strip():v.replace('\r','').replace('\n',r'\n') for k,v in pairs}
def audit(base):
    result = []
    for folder in sorted(base.iterdir()):
        if not folder.is_dir(): continue
        en = parse(folder/'en_US.rsl') if (folder/'en_US.rsl').exists() else {}
        ar = parse(folder/'ar_AR.rsl') if (folder/'ar_AR.rsl').exists() else {}
        placeholders = lambda s: sorted(re.findall(r'(?<!\{)\{\d+(?:[^}]*)\}(?!\})',s))
        result.append(dict(group=folder.name, english=len(en), arabic=len(ar),
            missingArabic={k:v for k,v in en.items() if k not in ar}, missingEnglish={k:v for k,v in ar.items() if k not in en},
            placeholderErrors=[k for k in en.keys()&ar.keys() if placeholders(en[k])!=placeholders(ar[k])],
            empty=[lang+':'+k for lang,values in [('en_US',en),('ar_AR',ar)] for k,v in values.items() if not v.strip()],
            missingPacks=[lang for lang in ['en_US','ar_AR'] if not (folder/(lang+'.rsl')).exists()],
            duplicateKeys=[lang+':'+k for lang in ['en_US','ar_AR'] if (folder/(lang+'.rsl')).exists()
                for k in set(re.findall(r'^([^=\n]+)=', (folder/(lang+'.rsl')).read_text(encoding='utf-8-sig'),re.M))
                if len(re.findall('^'+re.escape(k)+'=',(folder/(lang+'.rsl')).read_text(encoding='utf-8-sig'),re.M))>1],
            vietnamese=[lang+':'+k for lang,values in [('en_US',en),('ar_AR',ar)] for k,v in values.items()
                if re.search('[\u1ea0-\u1ef9\u0103\u0111\u01a1\u01b0]',v)]))
    return result
if __name__=='__main__':
    report = audit(root/'Build/Data/Languages')
    (root/'artifacts').mkdir(exist_ok=True)
    (root/'artifacts/localization-audit.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False,indent=2))
    if '--strict' in sys.argv and any(any(r[k] for k in ['missingArabic','missingEnglish','placeholderErrors','empty','missingPacks','duplicateKeys','vietnamese']) for r in report): sys.exit(1)

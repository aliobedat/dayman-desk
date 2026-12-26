import glob,os,sys
# Joins the Arabic and Latin parts of the font packages under fs/ into fonts/
from fontTools.ttLib import TTFont
from fontTools import merge
for d in sorted(os.listdir('fs')):
    for w in ('400','700'):
        subs=[f'fs/{d}/package/files/{d}-{s}-{w}-normal.woff2' for s in ('arabic','latin','latin-ext')]
        subs=[s for s in subs if os.path.exists(s)]
        if not subs: continue
        t=[]
        for i,s in enumerate(subs):
            f=TTFont(s); f.flavor=None
            for k in ('GDEF','STAT','fvar','avar','gvar','HVAR','DSIG','meta'): 
                if k in f and k!='GDEF': del f[k]
            p=f'/tmp/_{i}.ttf'; f.save(p); t.append(p)
        out=f'fonts/{d}-{w}.ttf'
        try:
            if len(t)>1: merge.Merger().merge(t).save(out)
            else: os.replace(t[0],out)
            c=TTFont(out).getBestCmap(); print(d,w,len(c),all(ord(x) in c for x in 'المجموع0123456789.,ABCabc:%'))
        except Exception as e: print(d,w,'ERR',type(e).__name__,str(e)[:120])

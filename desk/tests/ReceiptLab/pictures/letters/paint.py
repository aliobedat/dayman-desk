"""Pieces of printed text with their truth, for training: python gen.py OUT N SEED FONTS"""
import sys,os,random,re,glob,unicodedata,multiprocessing as mp
import numpy as np
from PIL import Image,ImageDraw,ImageFont,ImageFilter
from bidi.algorithm import get_display
from fontTools.ttLib import TTFont
from wordfreq import top_n_list
H=32
AL="ءآأؤإئابةتثجحخدذرزسشصضطظعغفقكلمنهوىيپچگڤ"
CHARS=" !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]_abcdefghijklmnopqrstuvwxyz|~"+AL+"٠١٢٣٤٥٦٧٨٩٫٬،؛؟"
IDX={c:i+1 for i,c in enumerate(CHARS)}
MAP={'٪':'%','×':'x','–':'-','—':'-','…':'...','‘':"'",'’':"'",'“':'"','”':'"','ی':'ى','ک':'ك'}
AI=str.maketrans('0123456789','٠١٢٣٤٥٦٧٨٩')
def norm(s):
    s=''.join(MAP.get(c,c) for c in s)
    return re.sub('[\u064b-\u065f\u0670ـ\u200e\u200f]','',s)
def target(s,rtl):
    v=get_display(s,base_dir='R' if rtl else 'L')
    v=re.sub(' +',' ',norm(v)).strip()
    return [IDX[c] for c in v] if all(c in IDX for c in v) else None
def load():
    fonts=[]
    for f in sorted(glob.glob(sys.argv[4]+'/*.ttf'))+([] if 'held' in sys.argv[4] else glob.glob('/usr/share/fonts/truetype/liberation/*.ttf')+glob.glob('/usr/share/fonts/truetype/dejavu/DejaVuSans*.ttf')+glob.glob('/usr/share/fonts/truetype/freefont/Free*.ttf')):
        if 'Oblique' in f or 'Italic' in f or 'ExtraLight' in f: continue
        try: c=set(TTFont(f).getBestCmap())
        except Exception: continue
        fonts.append((f,c,all(ord(x) in c for x in AL[:36]),all(ord(x) in c for x in '٠١٢٣٤٥٦٧٨٩')))
    return fonts
def main_words():
    v=open('vocab.txt',encoding='utf8').read().split('\n')
    return ([x for x in v if re.search('[ء-ي]',x)],[x for x in v if not re.search('[ء-ي]',x)],
        [w for w in top_n_list('ar',60000) if re.fullmatch(f'[{AL}]+',w)],[w for w in top_n_list('en',40000) if re.fullmatch("[a-z']+",w)])
W=None
def amount(r):
    d=r.choice([0,0,2,2,2,3,3]); n=r.choice([r.randrange(10),r.randrange(100),r.randrange(1000),r.randrange(10000),r.randrange(1000000),r.randrange(1000)*r.choice([250,500,1000])])
    g=r.random()<0.45; th,dp=r.choice([(',','.')]*6+[('.',','),(' ','.'),(',',',')])
    s=f'{n:,}'.replace(',',th) if g else str(n)
    if d: s+=dp+f'{r.randrange(10**d):0{d}d}' if r.random()<.6 else dp+('5'+'0'*(d-1) if r.random()<.5 else '0'*d)
    return ('-' if r.random()<.05 else '')+s
def digits(r,ar):
    k=r.random()
    if k<.55: s=amount(r)
    elif k<.68: 
        y,m,d=r.randrange(2015,2036),r.randrange(1,13),r.randrange(1,29); q=r.choice('/-./-'); s=r.choice([f'{d:02d}{q}{m:02d}{q}{y}',f'{y}{q}{m:02d}{q}{d:02d}',f'{d}{q}{m}{q}{y%100:02d}'])
        if r.random()<.4: s+=' '+f'{r.randrange(24):02d}:{r.randrange(60):02d}'
    elif k<.76: s=f'{r.randrange(24):02d}:{r.randrange(60):02d}'+(f':{r.randrange(60):02d}' if r.random()<.5 else '')
    elif k<.92: s=''.join(r.choice('0123456789') for _ in range(r.randrange(1,16)))
    else: s=''.join(r.choice('0123456789') for _ in range(r.randrange(1,8)))+r.choice('-/.')+''.join(r.choice('0123456789') for _ in range(r.randrange(1,8)))
    if ar:
        s=s.translate(AI)
        if r.random()<.6: s=s.replace(',','٬').replace('.','٫')
    return s
CUR=['JD','JOD','IQD','AED','SAR','EGP','LE','KWD','د.أ','دينار','د.ع','د.إ','درهم','ر.س','ريال','ج.م','د.ك','KD','$','SR','QAR','دك']
def text(r):
    voc_ar,voc_en,wa,we=W
    def aw(): return wa[min(len(wa)-1,int(r.random()**2.2*len(wa)))]
    def ew():
        w=we[min(len(we)-1,int(r.random()**2*len(we)))]; return r.choice([w.capitalize(),w.capitalize(),w.upper(),w])
    ar=r.random()<.45
    k=r.random()
    if k<.42: s=digits(r,ar)
    elif k<.42: s=''.join(r.choice('ABCDEFGHJKLMNPQRSTUVWXYZ') for _ in range(r.randrange(1,4)))+r.choice(['','-','/','#',' '])+''.join(r.choice('0123456789') for _ in range(r.randrange(2,9)))
    elif k<.46: s=''.join(r.choice('ABCDEFGHJKLMNPQRSTUVWXYZ0123456789') for _ in range(r.randrange(4,13)))
    elif k<.62: s=' '.join(aw() for _ in range(r.randrange(1,5)))
    elif k<.72: s=' '.join(ew() for _ in range(r.randrange(1,5)))
    elif k<.84:
        s=r.choice(voc_ar)
        if r.random()<.12: s+=' / '+r.choice(voc_en)
    elif k<.90:
        s=r.choice(voc_en); s=r.choice([s,s.upper(),s.title()])
    elif k<.97:
        q=digits(r,ar); a=r.random()<.65; w=r.choice(voc_ar) if a and r.random()<.6 else aw() if a else ew()
        s=r.choice([f'{w}: {q}',f'{w} {q}',f'{q} {r.choice(CUR)}',f'{r.choice(CUR)} {q}',f'{w} : {q}',f'{q} x {digits(r,ar)}',f'{w} {r.randrange(1,20)}%',f'{q} {w}',f'x{q}',f'{w}.',f'{w} -'])
    else: s=''.join(r.choice(CHARS) for _ in range(r.randrange(1,10)))
    if r.random()<.10:  # an amount with its currency or an «x» glued to it: «1,000IQD», «LE٤٧٫٥٠», «3x»
        q=digits(r,ar); c=r.choice(CUR+['x','X','x','%','*']); s=r.choice([q+c,c+q,q+' '+c,c+' '+q,f'{r.randrange(1,30)}x {q}',f'{q} x{r.randrange(1,30)}',f'{q} x {r.randrange(1,30)}'])
    if r.random()<.06 and re.search('[ء-ي]{4}',s):  # «المجمـــــوع»
        at=[i for i in range(1,len(s)) if s[i-1] in 'بتثجحخسشصضطظعغفقكلمنهيئ' and s[i] in 'بتثجحخسشصضطظعغفقكلمنهيئاوردذزةىآأإ']
        if at: i=r.choice(at); s=s[:i]+'ـ'*r.randrange(1,9)+s[i:]
    if r.random()<.09: s=s+r.choice([':',' :','.','-','*'])
    if r.random()<.03: s=r.choice(['(','*','#','- '])+s
    if r.random()<.02: s='('+s+')'
    return re.sub(' +',' ',s).strip()
FC={}
def font(p,s):
    if (p,s) not in FC:
        if len(FC)>400: FC.clear()
        FC[p,s]=ImageFont.truetype(p,s,layout_engine=ImageFont.Layout.RAQM)
    return FC[p,s]
def paint(r,s,fonts):
    isar=bool(re.search('[\u0600-\u06ff]',s)); need={ord(c) for c in s if c!=' '}
    for _ in range(30):
        f=r.choice(fonts)
        if (not isar or f[2]) and need<=f[1]: break
    else: return None
    rtl=isar and not re.fullmatch('[٠-٩٫٬ .,:/x-]+',s)
    if rtl is False and isar: rtl=r.random()<.5
    t=target(s,rtl)
    if not t or len(t)>60: return None
    mode=r.choices(['mono','thr','drawn','dith','half'],[.25,.35,.25,.04,.11])[0]
    size=r.choice([r.uniform(12,20),r.uniform(14,24),r.uniform(16,30),r.uniform(16,30),r.uniform(22,46)]); zoom=3 if mode=='drawn' else 1
    if mode=='half': size=r.uniform(12,24)
    size=max(12,round(size*zoom)) if mode!='half' else round(size)
    ft=font(f[0],size); kw=dict(direction='rtl' if rtl else 'ltr'); 
    if rtl: kw['language']='ar'
    b=ft.getbbox(s,anchor='ls',**kw); w,h=b[2]-b[0],b[3]-b[1]
    if w<1 or h<1 or w>1800*zoom: return None
    p=4*zoom
    im=Image.new('L',(w+2*p,h+2*p),255); d=ImageDraw.Draw(im)
    if mode=='mono': d.fontmode='1'
    d.text((p-b[0],p-b[1]),s,font=ft,fill=0,anchor='ls',**kw)
    if mode=='dith': im=im.point(lambda v:60+v*195//255).convert('1',dither=Image.Dither.FLOYDSTEINBERG).convert('L')
    else: 
        lv=r.choice([70,96,128,128,128,160,190]); im=im.point(lambda v:255 if v>=lv else 0)
    if mode=='half':
        q=r.choice([(2,2),(1,2),(2,1),(2,2)]); im=im.resize((im.width*q[0],im.height*q[1]),Image.NEAREST)
    a=np.asarray(im)<128
    q=r.random()
    if q<.07: a[:,1:]|=a[:,:-1].copy()           # double strike
    elif q<.09: a[1:]|=a[:-1].copy()
    if r.random()<.08:
        m=np.random.random(a.shape); a=np.where(m<.002,True,np.where(m<.006,False,a))
    if r.random()<.03: a=a&(np.random.random(a.shape)>.08)
    ys=np.flatnonzero(a.any(1)); xs=np.flatnonzero(a.any(0))
    if len(ys)<3: return None
    a=a[ys[0]:ys[-1]+1,xs[0]:xs[-1]+1]; h,w=a.shape
    # the band of the printed row may be taller than this piece
    big=max(h,round(size/zoom*zoom*r.uniform(.5,1.05)))
    up=r.randrange(0,max(1,big-h+1)); dn=big-h-up
    if r.random()<.35: up+=r.randrange(0,max(2,big//5)); dn+=r.randrange(0,max(2,big//5))
    c=Image.fromarray(np.where(a,0,255).astype(np.uint8)); hh=h+up+dn
    if min(3,hh)>hh: return None
    can=Image.new('L',(w,hh),255); can.paste(c,(0,up))
    nw=max(4,round(w*H/hh*r.choice([1,1,1,r.uniform(.8,1.25)])))
    if nw>900: return None
    can=can.resize((nw,H),Image.BOX if hh>=H else Image.BILINEAR)
    if nw/2<len(t)+sum(x==y for x,y in zip(t,t[1:]))+1: return None
    return 255-np.asarray(can),t
def work(a):
    n,seed=a; r=random.Random(seed); np.random.seed(seed); out=[]
    global W; W=W or main_words(); fonts=load()
    arf=[f for f in fonts if f[2]]
    while len(out)<n:
        s=text(r)
        try: q=paint(r,s,arf if re.search('[ء-ي]',s) else fonts)
        except (ValueError,OSError): q=None
        if q: out.append(q)
    return out
if __name__=='__main__':
    out,n,seed=sys.argv[1],int(sys.argv[2]),int(sys.argv[3]); chunk=5000
    with mp.Pool(2) as p: parts=p.map(work,[(chunk,seed*100000+i) for i in range(n//chunk)],chunksize=1)
    items=[x for q in parts for x in q]
    ws=np.array([i.shape[1] for i,_ in items]); off=np.concatenate([[0],np.cumsum(ws)])
    img=np.concatenate([i for i,_ in items],1).T.copy()  # columns first
    ls=np.array([len(t) for _,t in items]); lab=np.concatenate([t for _,t in items]).astype(np.uint8)
    [np.save(out+'.'+k,v) for k,v in dict(img=img,off=off,lab=lab,loff=np.concatenate([[0],np.cumsum(ls)])).items()]; print(len(items),img.shape,ws.mean())

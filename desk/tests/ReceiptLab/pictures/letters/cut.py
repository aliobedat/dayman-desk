"""Pieces of the labelled receipts, cut and made black and white as the program sees them. python cut.py eg|ar OUTPREFIX"""
import sys,glob,io,json,random,re,multiprocessing as mp,numpy as np
which,out=sys.argv[1],sys.argv[2]; sys.argv=['x','x','0','0','fonts']
from paint import CHARS,IDX,norm,H
from bidi.algorithm import get_display
from PIL import Image
import cv2
U='/mnt/user-data/uploads/new-chat-2/*/Claude-Desk-Plus/'
def shown(w,rtl,after=False):
    if after and rtl and re.search('[0-9]',w) and not re.search('[A-Za-z\u0621-\u064a]',w): return norm(get_display('\u0621 '+w,base_dir='R')).replace('\u0621','').strip()
    return norm(get_display(w,base_dir='R' if rtl else 'L')).strip()
def piece(g,box,r,photo,noisy):
    p=np.float32(box); w=max(np.linalg.norm(p[1]-p[0]),np.linalg.norm(p[2]-p[3])); h=max(np.linalg.norm(p[3]-p[0]),np.linalg.norm(p[2]-p[1]))
    if h<12 or w<3: return None
    z=1 if h>=22 else 2; m=max(2,.18*h)
    M=cv2.getPerspectiveTransform(p,np.float32([[m,m],[m+w,m],[m+w,m+h],[m,m+h]])*z); W,Hh=int((w+2*m)*z),int((h+2*m)*z)
    c=cv2.warpPerspective(g,M,(W,Hh),flags=cv2.INTER_CUBIC,borderValue=255).astype(np.float32)
    lo,hi=np.percentile(c,2),np.percentile(c,90)
    if hi-lo<40: return None
    t=lo+(hi-lo)*r.choice([.45,.5,.55,.6,.65,.7]) if noisy else lo+(hi-lo)*.58
    a=(c<t).astype(np.uint8); k=int(m*z); hz=h*z
    # what stands outside the row (a neighbour's foot) and the lines of a table are no part of it
    n,lab,S,C=cv2.connectedComponentsWithStats(a,connectivity=8); off=np.zeros(n,bool)
    for i in range(1,n):
        x0,y0,w0,h0,_=S[i]; cy=y0+h0/2; cx=x0+w0/2
        off[i]=cy<k-1 or cy>k+hz+1 or (y0==0 or y0+h0>=Hh) and (cy<k+.12*hz or cy>k+.88*hz) or w0>2.2*hz and h0<.16*hz or h0>=.95*Hh and w0<.2*hz and (cx<k*1.2 or cx>W-k*1.2)
    a=(a>0)&~off[lab]
    ys=np.flatnonzero(a.any(1)); xs=np.flatnonzero(a.any(0))
    if len(ys)<3 or len(xs)<2: return None
    a=a[ys[0]:ys[-1]+1,xs[0]:xs[-1]+1]; h,w=a.shape
    if noisy:
        q=r.random()
        if q<.06: a[:,1:]|=a[:,:-1].copy()
        elif q<.1 and h>20: a=a&(np.random.random(a.shape)>.03)
    big=max(h,round(h*r.uniform(1,1.6 if noisy else 1.25)));
    # (a small mark or a dash is seen in the room of its row)
    big=max(big,int(.75*(p[3][1]-p[0][1])*z)); up=r.randrange(0,max(1,big-h+1)); hh=big
    can=Image.new('L',(w,hh),255); can.paste(Image.fromarray(np.where(a,0,255).astype(np.uint8)),(0,up))
    nw=max(4,round(w*H/hh)); 
    if nw>900: return None
    return 255-np.asarray(can.resize((nw,H),Image.BOX if hh>=H else Image.BILINEAR))
def give(im,text):
    if im is None: return None
    v=re.sub(' +',' ',text).strip()
    if not v or len(v)>60 or not all(c in IDX for c in v): return None
    t=[IDX[c] for c in v]
    return (im,t) if im.shape[1]/2>=len(t)+sum(x==y for x,y in zip(t,t[1:]))+1 else None
def eg(f):
    import pyarrow.parquet as pq
    r=random.Random(f); np.random.seed(abs(hash(f))%2**31); res={'train':[],'test':[]}
    for row in pq.read_table(f).to_pylist():
        st=json.loads(row['style'])
        if row['kind']=='handwritten': continue
        shop=json.loads(row['receipt'])['merchant_ar']; side='test' if shop in TEST else 'train'
        g=cv2.imdecode(np.frombuffer(row['image']['bytes'],np.uint8),0); lines=json.loads(row['lines']); words=json.loads(row['words'])
        over=[np.array(o['polygon']) for o in json.loads(row['overlays'])]; by={}
        strong={}
        for w in words:
            i=w['line']; w['after']=strong.get(i,'')=='A'; by.setdefault(i,[]).append(w)
            k=re.findall('[A-Za-z\u0621-\u064a]',w['text'])
            if k: strong[i]='A' if k[-1]>'\u0600' else 'L'
        for i,ws in by.items():
            L=lines[i]; rtl=L['cls']!='ltr' and bool(re.search('[ء-ي]',L['text'])) or (not re.search('[A-Za-z]',L['text']) and L['cls']!='ltr')
            ws.sort(key=lambda w:min(p[0] for p in w['polygon'])); lp=np.array(L['polygon'])
            if any(lp[:,0].min()<o[:,0].max() and o[:,0].min()<lp[:,0].max() and lp[:,1].min()<o[:,1].max()+4 and o[:,1].min()-4<lp[:,1].max() for o in over): continue
            cur=[]; gs=[]
            for w in ws:
                P=w['polygon']; h=max(8,np.linalg.norm(np.array(P[3])-P[0]))
                if cur and P[0][0]-cur[-1]['polygon'][1][0]>.75*h: gs.append(cur); cur=[]
                cur.append(w)
            gs.append(cur)
            for q in gs:
                # sometimes a part of it: the program cuts there too
                if len(q)>7: q=q[:r.randrange(1,8)]
                elif len(q)>1 and r.random()<.3: a=r.randrange(len(q)); q=q[a:r.randrange(a,len(q))+1]
                a,b=q[0]['polygon'],q[-1]['polygon']
                P=np.array([w['polygon'] for w in q]); u=np.array(b[1])-a[0]; u=u/max(1e-6,np.linalg.norm(u)); v=np.array([-u[1],u[0]]); o=np.array(a[0]); A=(P.reshape(-1,2)-o)@u; B=(P.reshape(-1,2)-o)@v
                box=[o+u*x+v*y for x,y in((A.min(),B.min()),(A.max(),B.min()),(A.max(),B.max()),(A.min(),B.max()))]
                z=give(piece(g,box,r,st['mode'],side=='train'),' '.join(shown(w['text'],rtl,w['after']) for w in q))
                if z: res[side].append(z+((st['mode'],st['font']),))
    return res
def ar(line):
    d=json.loads(line); r=random.Random(d['id']); g=cv2.imread(glob.glob(U+'AR/'+d['file_name'])[0],0); res=[]
    k=700/max(g.shape[1],1); bg=cv2.medianBlur(cv2.resize(g,None,fx=.25,fy=.25),31); bg=cv2.resize(bg,(g.shape[1],g.shape[0])); g=np.clip(g.astype(np.float32)/np.maximum(bg,1)*235,0,255).astype(np.uint8)
    for a in d['annotations']:
        t=a['text'].strip()
        if a['label']==0 or not t: continue
        box=np.array(a['box'],float).reshape(4,2); rtl=bool(re.search('[ء-ي]',t))
        if box[1][0]<=box[0][0]: continue
        for _ in range(4 if d['id']<=70 else 1):
            z=give(piece(g,box,r,'photo',d['id']<=70),' '.join(shown(t,rtl).split()))
            if z: res.append(z+(('ar','real'),))
    return {'train' if d['id']<=70 else 'test':res}
def save(p,items):
    ws=np.array([i[0].shape[1] for i in items]); ls=[len(i[1]) for i in items]
    np.save(p+'.img',np.concatenate([i[0] for i in items],1).T.copy()); np.save(p+'.off',np.concatenate([[0],np.cumsum(ws)])); np.save(p+'.lab',np.concatenate([i[1] for i in items]).astype(np.uint8)); np.save(p+'.loff',np.concatenate([[0],np.cumsum(ls)])); json.dump([i[2] for i in items],open(p+'.kind.json','w')); print(p,len(items))
TEST=set()
if __name__=='__main__':
    if which=='eg':
        import pyarrow.parquet as pq
        fs=sorted(glob.glob(U+'EG/data/*.parquet'))
        for f in fs:
            for row in pq.read_table(f,columns=['split','receipt']).to_pylist():
                if row['split']!='train': TEST.add(json.loads(row['receipt'])['merchant_ar'])
        print('exam shops',len(TEST),flush=True)
        with mp.get_context('fork').Pool(2) as p: R=p.map(eg,fs,chunksize=1)
    else:
        with mp.Pool(2) as p: R=p.map(ar,open(glob.glob(U+'AR/metadata.jsonl')[0],encoding='utf8').read().splitlines())
    for s in('train','test'): save(f'{out}{s}',[x for q in R for x in q.get(s,[])])

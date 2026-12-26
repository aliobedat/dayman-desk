import sys,numpy as np,torch,re
a=sys.argv; src,pool=a[1],a[2]; show=int(a[3]) if len(a)>3 else 0; sys.argv=['x','x','0','0','fonts']
from paint import CHARS
from net import Net
sd=torch.load(src); c=(sd['stem.0.weight'].shape[0],sd['body.0.p.weight'].shape[0],sd['body.3.p.weight'].shape[0],sd['flat.0.weight'].shape[0]); deep=len({k.split('.')[1] for k in sd if k.startswith('line')})
n=Net(len(CHARS)+1,c,deep); n.load_state_dict(sd); n.eval()
d={k:np.load(f'{pool}.{k}.npy') for k in('img','off','lab','loff')}; g={}; bad=[]
with torch.no_grad():
    for i in range(0,min(len(d['off'])-1,4000)):
        im=d['img'][d['off'][i]:d['off'][i+1]].T; im=np.pad(im,((0,0),(4,4+im.shape[1]%2))).copy()
        y=torch.softmax(n(torch.from_numpy(im)[None,None].float()/255)[0],0); p,b=y.max(0); s='';q=[];last=0
        for t in range(len(b)):
            k=int(b[t])
            if k and k!=last: s+=CHARS[k-1]; q.append(float(p[t]))
            elif k: q[-1]=max(q[-1],float(p[t]))
            last=k
        t=''.join(CHARS[k-1] for k in d['lab'][d['loff'][i]:d['loff'][i+1]])
        k='num-ar' if re.fullmatch('[٠-٩٫٬ .,:/-]+',t) else 'num' if re.fullmatch('[0-9 .,:/-]+',t) else 'arabic' if re.search('[ء-ي]',t) else 'latin'
        z=g.setdefault(k,[0,0,[]]); z[0]+=1; ok=s==t; z[1]+=ok; z[2].append((min(q or [0]),ok))
        if not ok: bad.append((k,t[::-1] if k=='arabic' else t,s[::-1] if k=='arabic' else s,round(min(q or [0]),2)))
for k,z in g.items():
    s=sorted(z[2],reverse=True); m=[(sum(1 for p,o in s if p>=th),sum(1 for p,o in s if p>=th and not o)) for th in (.5,.9,.99)]; print(k,z[0],f'{100*z[1]/z[0]:.1f}%','sure>=.5/.9/.99 (n,wrong):',m)
print([b for b in bad if b[0][:3]=='num' and b[3]>=.8])
import random; random.seed(3)
for b in random.sample(bad,min(show,len(bad))): print(b)

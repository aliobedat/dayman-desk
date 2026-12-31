"""A shipped .bin as a network that can be trained on: its running averages are measured layer by layer, so it says the very same."""
import sys,struct,numpy as np,torch
src,out,pools=sys.argv[1],sys.argv[2],sys.argv[3].split(','); sys.argv=['x','x','0','0','fonts']
from paint import CHARS
from net import Net
f=open(src,'rb'); assert struct.unpack('<i',f.read(4))[0]==0x314C5044
l=0;s=0
while True:
    b=f.read(1)[0]; l|=(b&127)<<s; s+=7
    if b<128: break
assert f.read(l).decode()==CHARS
def rd():
    a,b,kh,kw,sh,sw,g=struct.unpack('<HHBBBB?',f.read(9)); e=(1 if g else a)*kh*kw; W=[];B=[]
    for _ in range(b): q,z=struct.unpack('<ff',f.read(8)); W.append(np.frombuffer(f.read(e),np.int8)*q); B.append(z)
    return (a,b),torch.tensor(np.array(W),dtype=torch.float32).reshape(b,1 if g else a,kh,kw),torch.tensor(B)
stem=rd(); body=[(rd(),rd()) for _ in range(f.read(1)[0])]; flat=rd(); line=[(rd(),rd()) for _ in range(f.read(1)[0])]; last=rd()
c=(stem[0][1],body[0][1][0][1],body[3][1][0][1],flat[0][1]); n=Net(len(CHARS)+1,c,len(line)); print(c,len(line))
pairs=[(n.stem[0],n.stem[1],stem)]+[x for d,(a,b) in zip(n.body,body) for x in((d.d,d.n1,a),(d.p,d.n2,b))]+[(n.flat[0],n.flat[1],flat)]+[x for d,(a,b) in zip(n.line,line) for x in((d.d,d.n1,a),(d.p,d.n2,b))]
with torch.no_grad():
    for cv,bn,(_,W,B) in pairs: cv.weight.copy_(W); bn.weight.fill_(1); bn.bias.copy_(B); bn.running_mean.zero_(); bn.running_var.fill_(1); bn.eps=1e-5
    n.out.weight.copy_(last[1]); n.out.bias.copy_(last[2]); n.eval()
    D=[{k:np.load(f'{p}.{k}.npy',mmap_mode='r' if k=='img' else None) for k in('img','off')} for p in pools]; rng=np.random.RandomState(1); X=[]
    for q in range(8):
        d=D[q%len(D)]; I=rng.randint(len(d['off'])-1,size=900); I=I[np.argsort(np.diff(d['off'])[I])][q*96:][:64]; w=[int(d['off'][i+1]-d['off'][i]) for i in I]; x=np.zeros((len(I),32,(max(w)+24)//16*16),np.uint8)
        for j,i in enumerate(I): x[j,:,4:4+w[j]]=d['img'][d['off'][i]:d['off'][i+1]].T
        X.append(torch.from_numpy(x)[:,None].float()/255)
    st={}; hs=[]
    for cv,bn,_ in pairs: hs.append(cv.register_forward_hook(lambda m,i,o,bn=bn:st.setdefault(bn,[]).append((o.mean((0,2,3)),(o*o).mean((0,2,3))))))
    y0=n(X[1]); st.clear(); [n(x) for x in X]; [h.remove() for h in hs]
    for cv,bn,(_,W,B) in pairs:
        m=torch.stack([a for a,_ in st[bn]]).mean(0); v=(torch.stack([b for _,b in st[bn]]).mean(0)-m*m).clamp_min(1e-4); bn.running_mean.copy_(m); bn.running_var.copy_(v); g=torch.sqrt(v+bn.eps); bn.weight.copy_(g); bn.bias.copy_(B+m)
    print('same answer, largest difference',float((n(X[1])-y0).abs().max()))
torch.save(n.state_dict(),out)

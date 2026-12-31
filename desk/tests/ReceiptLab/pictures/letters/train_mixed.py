import sys,time,numpy as np,torch,torch.nn.functional as F,random,glob
sys.argv+=['x']*3
import json
from net import Net
args=json.loads(sys.argv[1]); pools=args['pools']; steps=args.get('steps',0); hours=args.get('hours'); out=args['out']; lr=args.get('lr',3e-3)
sys.argv=['x','x','0','0','fonts']
from paint import CHARS
torch.set_num_threads(__import__('os').cpu_count()); torch.manual_seed(args.get('seed',0)); rng=random.Random(args.get('seed',0))
D=[{k:np.load(f'{p}.{k}.npy',mmap_mode='r' if k=='img' else None) for k in('img','off','lab','loff')} for p in pools]
net=Net(len(CHARS)+1,tuple(args.get('c',(24,48,96,160))),args.get('deep',6)); print(sum(p.numel() for p in net.parameters()))
if args.get('init'): net.load_state_dict(torch.load(args['init']))
net=net.to(memory_format=torch.channels_last)
opt=torch.optim.AdamW(net.parameters(),lr=lr,weight_decay=1e-2); 
import math
flags=open('/proc/cpuinfo').read(); half='avx512_bf16' in flags or 'amx_bf16' in flags
def rate(done): return lr*(done/.05 if done<.05 else .5*(1+math.cos(math.pi*(done-.05)/.95))+.002)  # up, then down along the time given
import itertools
order=[]
def batches():  # half of every batch painted, half cut from receipts, of about one width: the running averages see both
    B=args.get('batch',96)//2; P=[d for d,p in zip(D,pools) if p[0]=='p']; R=[d for d,p in zip(D,pools) if p[0]!='p']
    def sets(ds):
        while True:
            d=rng.choice(ds); ids=np.random.permutation(len(d['off'])-1)[:B*40]; ids=ids[np.argsort(np.diff(d['off'])[ids],kind='stable')]; yield d,[ids[q*B:(q+1)*B] for q in range(40)]
    a,b=sets(P),sets(R)
    while True:
        (d,x),(e,y)=next(a),next(b)
        for q in rng.sample(range(40),40): yield d,x[q],e,y[q]
def make(*z):
    x=[part(z[i],z[i+1]) for i in(0,2)]; W=max(a[0].shape[2] for a in x)
    im=np.concatenate([np.pad(a[0],((0,0),(0,0),(0,W-a[0].shape[2]))) for a in x])
    return torch.from_numpy(im)[:,None].float()/255,torch.from_numpy(np.concatenate([a[1] for a in x])),torch.tensor(x[0][2]+x[1][2]),torch.tensor(x[0][3]+x[1][3])
def part(d,ids):
    w=[int(d['off'][i+1]-d['off'][i]) for i in ids]; W=(max(w)+8+15)//16*16; x=np.zeros((len(ids),32,W),np.uint8)
    for j,i in enumerate(ids): o=rng.randrange(0,5); x[j,:,o:o+w[j]]=d['img'][d['off'][i]:d['off'][i+1]].T
    lab=np.concatenate([d['lab'][d['loff'][i]:d['loff'][i+1]] for i in ids]); L=[int(d['loff'][i+1]-d['loff'][i]) for i in ids]
    return x,lab.astype(np.int64),L,[min((a+9)//2,W//2) for a in w]
t0=time.time(); run=None
for m in net.modules():
    if isinstance(m,torch.nn.BatchNorm2d): m.momentum=.01
fixed=False
for k,z in enumerate(batches()):
    done=(time.time()-t0)/3600/hours if hours else k/steps
    if done>=1: break
    for g in opt.param_groups: g['lr']=rate(done)
    if done>.8 and not fixed:  # the last part learns with the averages it will be used with
        fixed=True; [m.eval() for m in net.modules() if isinstance(m,torch.nn.BatchNorm2d)]
    x,lab,L,T=make(*z)
    with torch.autocast('cpu',torch.bfloat16,enabled=half): y=net(x.to(memory_format=torch.channels_last))
    lp=F.log_softmax(y.float(),1).permute(2,0,1)
    loss=F.ctc_loss(lp,lab,T,L,zero_infinity=True)
    opt.zero_grad(); loss.backward(); torch.nn.utils.clip_grad_norm_(net.parameters(),5); opt.step()
    run=loss.item() if run is None else .98*run+.02*loss.item()
    if k%200==0: print(k,round(run,4),round(time.time()-t0),flush=True)
    if k%1000==999: torch.save(net.state_dict(),out)
torch.save(net.state_dict(),out)

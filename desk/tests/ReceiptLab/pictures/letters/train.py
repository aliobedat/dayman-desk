import sys,time,numpy as np,torch,torch.nn.functional as F,random,glob
sys.argv+=['x']*3
import json
from net import Net
args=json.loads(sys.argv[1]); pools=args['pools']; steps=args['steps']; out=args['out']; lr=args.get('lr',3e-3)
sys.argv=['x','x','0','0','fonts']
from paint import CHARS
torch.set_num_threads(2); torch.manual_seed(args.get('seed',0)); rng=random.Random(args.get('seed',0))
D=[{k:np.load(f'{p}.{k}.npy',mmap_mode='r' if k=='img' else None) for k in('img','off','lab','loff')} for p in pools]
net=Net(len(CHARS)+1,tuple(args.get('c',(24,48,96,160))),args.get('deep',6)); print(sum(p.numel() for p in net.parameters()))
if args.get('init'): net.load_state_dict(torch.load(args['init']))
net=net.to(memory_format=torch.channels_last)
opt=torch.optim.AdamW(net.parameters(),lr=lr,weight_decay=1e-2); sch=torch.optim.lr_scheduler.OneCycleLR(opt,lr,total_steps=steps,pct_start=.08)
import itertools
order=[]
def batches():
    B=args.get('batch',96)
    while True:
        d=rng.choice(D); n=len(d['off'])-1; ids=np.random.permutation(n)[:B*40]; ws=np.diff(d['off'])[ids]; ids=ids[np.argsort(ws,kind='stable')]
        for q in rng.sample(range(40),40):
            yield d,ids[q*B:(q+1)*B]
def make(d,ids):
    w=[int(d['off'][i+1]-d['off'][i]) for i in ids]; W=(max(w)+8+15)//16*16; x=np.zeros((len(ids),32,W),np.uint8)
    for j,i in enumerate(ids): o=rng.randrange(0,5); x[j,:,o:o+w[j]]=d['img'][d['off'][i]:d['off'][i+1]].T
    lab=np.concatenate([d['lab'][d['loff'][i]:d['loff'][i+1]] for i in ids]); L=[int(d['loff'][i+1]-d['loff'][i]) for i in ids]
    return torch.from_numpy(x)[:,None].float()/255,torch.from_numpy(lab.astype(np.int64)),torch.tensor(L),torch.tensor([min((a+9)//2,W//2) for a in w])
t0=time.time(); run=None
for k,(d,ids) in enumerate(itertools.islice(batches(),steps)):
    x,lab,L,T=make(d,ids)
    with torch.autocast('cpu',torch.bfloat16): y=net(x.to(memory_format=torch.channels_last))
    lp=F.log_softmax(y.float(),1).permute(2,0,1)
    loss=F.ctc_loss(lp,lab,T,L,zero_infinity=True)
    opt.zero_grad(); loss.backward(); torch.nn.utils.clip_grad_norm_(net.parameters(),5); opt.step(); sch.step()
    run=loss.item() if run is None else .98*run+.02*loss.item()
    if k%200==0 or k==steps-1: print(k,round(run,4),round(time.time()-t0),flush=True)
    if k%1000==999: torch.save(net.state_dict(),out)
torch.save(net.state_dict(),out)

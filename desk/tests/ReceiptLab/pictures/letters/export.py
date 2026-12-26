import sys,struct,torch
a=sys.argv; src,out=a[1],a[2]; sys.argv=['x','x','0','0','fonts']
from paint import CHARS
from net import Net,DS
sd=torch.load(src); c=(sd['stem.0.weight'].shape[0],sd['body.0.p.weight'].shape[0],sd['body.3.p.weight'].shape[0],sd['flat.0.weight'].shape[0]); deep=len({k.split('.')[1] for k in sd if k.startswith('line')})
n=Net(len(CHARS)+1,c,deep); n.load_state_dict(sd); n.eval()
o=open(out,'wb'); o.write(struct.pack('<i',0x314C5044)); b=CHARS.encode(); 
l=len(b); s=b''
while l>=128: s+=bytes([l&127|128]); l>>=7
o.write(s+bytes([l])+b)
def conv(m,bn=None):
    w=m.weight.detach().clone(); bias=m.bias.detach().clone() if m.bias is not None else torch.zeros(w.shape[0])
    if bn is not None:
        g=bn.weight/torch.sqrt(bn.running_var+bn.eps); w=w*g[:,None,None,None]; bias=bias*g+bn.bias-bn.running_mean*g
    w=w.detach();bias=bias.detach()
    o.write(struct.pack('<HHBBBB?',m.in_channels,m.out_channels,*m.kernel_size,*m.stride,m.groups>1))
    for i in range(w.shape[0]):
        k=w[i].flatten(); q=max(float(k.abs().max())/127,1e-12); o.write(struct.pack('<ff',q,float(bias[i]))+bytes((torch.round(k/q).clamp(-127,127).to(torch.int8).numpy().tobytes())))
conv(n.stem[0],n.stem[1])
for part in (n.body,None,n.line):
    if part is None: conv(n.flat[0],n.flat[1]); continue
    o.write(bytes([len(part)]))
    for d in part: conv(d.d,d.n1); conv(d.p,d.n2)
conv(n.out); o.close()

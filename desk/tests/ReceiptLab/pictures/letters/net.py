import torch,torch.nn as nn
class DS(nn.Module):  # depthwise then pointwise, with the way past it
    def __init__(s,a,b,k,stride=(1,1)):
        super().__init__(); s.d=nn.Conv2d(a,a,k,stride,(k[0]//2,k[1]//2),groups=a,bias=False); s.n1=nn.BatchNorm2d(a); s.p=nn.Conv2d(a,b,1,bias=False); s.n2=nn.BatchNorm2d(b); s.r=a==b and stride==(1,1)
    def forward(s,x):
        y=torch.relu(s.n1(s.d(x))); y=s.n2(s.p(y)); return torch.relu(x+y if s.r else y)
class Net(nn.Module):
    def __init__(s,classes,c=(24,48,96,160),deep=6):
        super().__init__(); a,b,d,e=c
        s.stem=nn.Sequential(nn.Conv2d(1,a,3,(2,1),1,bias=False),nn.BatchNorm2d(a),nn.ReLU())      # 16 high
        s.body=nn.Sequential(DS(a,b,(3,3),(2,2)),DS(b,b,(3,3)),DS(b,b,(3,3)),                       # 8, half width
            DS(b,d,(3,3),(2,1)),DS(d,d,(3,3)),DS(d,d,(3,3)))                                        # 4
        s.flat=nn.Sequential(nn.Conv2d(d,e,(4,1),bias=False),nn.BatchNorm2d(e),nn.ReLU())           # 1
        s.line=nn.Sequential(*[DS(e,e,(1,9)) for _ in range(deep)]); s.drop=nn.Dropout(.1); s.out=nn.Conv2d(e,classes,1)
    def forward(s,x): return s.out(s.drop(s.line(s.flat(s.body(s.stem(x))))))[:,:,0]

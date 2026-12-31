"""Numbers with the same digit side by side, for training: python reps.py OUT N SEED FONTS"""
import sys,random,re
import paint
old=paint.text
def text(r):
    if r.random()<.25: return old(r)
    n=r.randrange(2,11); s=''; p=r.choice([.3,.5,.7])
    while len(s)<n: s+=s[-1] if s and r.random()<p else r.choice('0123456789')
    k=r.random()
    if k<.35 and n>3: d=r.choice([2,3]); s=s[:-d]+'.'+s[-d:]
    elif k<.45 and n>3: s=f'{int(s):,}'
    if r.random()<.55:
        s=s.translate(paint.AI)
        if r.random()<.6: s=s.replace(',','٬').replace('.','٫')
    if r.random()<.2: s=r.choice(['رقم: ','No ','#','فاتورة رقم ','الاجمالي ','INV-','Total '])+s
    return s
paint.text=text
if __name__=='__main__':
    import numpy as np,multiprocessing as mp
    out,n,seed=sys.argv[1],int(sys.argv[2]),int(sys.argv[3])
    with mp.Pool(2) as p: parts=p.map(paint.work,[(5000,seed*100000+i) for i in range(n//5000)],chunksize=1)
    items=[x for q in parts for x in q]; ws=np.array([i.shape[1] for i,_ in items]); ls=np.array([len(t) for _,t in items])
    np.save(out+'.img',np.concatenate([i for i,_ in items],1).T.copy()); np.save(out+'.off',np.concatenate([[0],np.cumsum(ws)])); np.save(out+'.lab',np.concatenate([t for _,t in items]).astype(np.uint8)); np.save(out+'.loff',np.concatenate([[0],np.cumsum(ls)])); print(len(items))

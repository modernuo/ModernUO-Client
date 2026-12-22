import sys
from collections import defaultdict
T=defaultdict(lambda:[0,0,0,0,0])
for f in sys.argv[1:]:
    R=[list(map(int,l.split(','))) for l in open(f)]; p=R[0][9]; since=0; last=None
    for i in range(1,len(R)-1):
        a,b,c=R[i-1],R[i],R[i+1]
        if b[4]!=last: last=b[4]; since=b[0]
        if not(a[6] and b[6] and c[6]) or b[0]-since<2_000_000: continue   # settle 0.2 s after a change
        d=(b[0]-a[0])/p; n=(c[0]-b[0])/p; df=(b[1]-a[1])&0xffff; t=T[b[4]]
        t[0]+=1; t[1]+=df>=2; t[2]+=df==0
        t[3]+=df==1 and d>1.5 and n>0.7   # shown late, and not because the compositor was late
        t[4]+=df==1 and d>1.5 and n<=0.7
print('aim  refreshes  never shown  same frame  late  | compositor late')
for k in sorted(T):
    n,s,r,l,c=T[k]; print(f'{k/8:5.3f} {n:6}   {100*s/n:6.2f}%   {100*r/n:6.2f}%  {100*l/n:5.2f}% | {100*c/n:5.2f}%')

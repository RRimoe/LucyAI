# char n-gram tf-idf; score of an action = combination of best and mean similarity; implementable in few lines of C#
import json,math,collections,unicodedata,re,sys
nz=lambda s:re.sub(r'[^a-z0-9]+',' ',''.join(c for c in unicodedata.normalize('NFD',s.lower()) if not unicodedata.combining(c))).strip()
def grams(s):
    o=collections.Counter()
    for w in nz(s).split():
        w=' '+w+' '
        for n in(3,4,5):
            for i in range(len(w)-n+1): o[w[i:i+n]]+=1
    return o
class Short:
    def __init__(s,docs): # (text,action)
        g=[(grams(t),a) for t,a in docs]; df=collections.Counter(k for x,_ in g for k in x); N=len(g)
        s.idf={k:math.log((N+1)/(v+1))+1 for k,v in df.items()}; s.D=[(s.vec(x),a) for x,a in g]
    def vec(s,x):
        v={k:(1+math.log(c))*s.idf[k] for k,c in x.items() if k in s.idf}; n=math.sqrt(sum(y*y for y in v.values())) or 1
        return {k:y/n for k,y in v.items()}
    def rank(s,t):
        q=s.vec(grams(t)); r=collections.defaultdict(list)
        for d,a in s.D: r[a].append(sum(y*d.get(k,0) for k,y in q.items()))
        return sorted(r,key=lambda a:-(max(r[a])+sum(sorted(r[a])[-3:])/3))

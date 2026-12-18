import csv,sys,statistics as st
rows=list(csv.reader(open(sys.argv[1],encoding='utf-8-sig')))
vals=[]
for r in rows[1:]:
    try: vals.append([float(x) for x in r[1:]])
    except: pass
names=['cpu','wsPrivate','private','handles','threads']
print(len(vals),'samples')
for i,n in enumerate(names):
    col=[v[i] for v in vals]
    if i==0: print('CPU avg %.2f%% of machine (max %.2f%%) [%.1f%% of one core avg]'%(st.mean(col)/8,max(col)/8,st.mean(col)))
    elif i<3: print(n,'%.1f MB avg, %.1f max'%(st.mean(col)/1048576,max(col)/1048576))
    else: print(n,'%.0f'%st.mean(col))

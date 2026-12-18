import os,tarfile,io,sys
t=tarfile.open('.claude-sync/nf-update.tgz'); n=w=0
for m in t.getmembers():
    if not m.isfile(): continue
    data=t.extractfile(m).read(); rel=m.name
    if os.path.exists(rel) and open(rel,'rb').read()==data: n+=1; continue
    os.makedirs(os.path.dirname(rel) or '.',exist_ok=True)
    open(rel,'wb').write(data); w+=1
print('same',n,'written',w)

# Gerador do AnimStanceLE.esp: efeitos-marcador + habilidades-seletor (sem quest/MCM; o menu e o KHA-OS).
# Uso: python tools/make_esp.py <pasta_de_saida>
import struct,json,zipfile,os,sys
OUT=sys.argv[1]
PLUG="AnimStanceLE.esp"
def z(s): return s.encode('cp1252')+b'\0'
def sub(t,d): return t+struct.pack('<H',len(d))+d
def rec(t,fid,subs,flags=0):
    d=b''.join(subs)
    return t+struct.pack('<IIIIHH',len(d),flags,fid,0,43,0)+d
def grp(label,recs):
    body=b''.join(recs)
    return b'GRUP'+struct.pack('<I',len(body)+24)+label+struct.pack('<IHHI',0,0,0,0)+body
M=1  # um master (Skyrim.esm) -> indice 01 nos formIDs locais
def fid(local): return (M<<24)|local
# --- MGEF (efeito marcador, so existe para as condicoes do OAR/DAR)
def mgef(local,edid,name):
    F=[('I',0x8000),('f',0.0),('I',0),('i',-1),('i',-1),('I',0),   # flags,custo,assoc,skill,resist,unk
       ('I',0),('f',0.0),('I',0),('I',0),('I',0),('I',0),            # luz,taper,hitshader,enchshader,minskill,area
       ('f',0.0),('f',0.0),('f',0.0),('f',0.0),                      # carga,curva,duracao,peso2AV
       ('I',1),('i',-1),('I',0),('I',0),                              # arquetipo=Script,AV,projetil,explosao
       ('I',0),('I',0),('i',-1),                                      # cast=constante,entrega=self,2AV
       ('I',0),('I',0),('I',0),('f',0.0),                             # arte cast,hit,impacto,uso
       ('I',0),('f',1.0),('I',0),('I',0),('I',0),                     # dual cast,escala,arte enc,vis,vis enc
       ('I',0),('I',0),('I',0),('I',0),('f',0.0),('f',0.0)]           # equip,imagespace,perk,som,ai
    data=struct.pack('<'+''.join(t for t,_ in F),*[v for _,v in F])
    assert len(data)==152,len(data)
    return rec(b'MGEF',fid(local),[sub(b'EDID',z(edid)),sub(b'FULL',z(name)),sub(b'DATA',data)])
def spel(local,edid,name,mg):
    spit=struct.pack('<IIIfIIffI',0,1,4,0.0,0,0,0.0,0.0,0)
    assert len(spit)==36
    return rec(b'SPEL',fid(local),[sub(b'EDID',z(edid)),sub(b'FULL',z(name)),sub(b'SPIT',spit),
        sub(b'EFID',struct.pack('<I',fid(mg))),sub(b'EFIT',struct.pack('<fII',0.0,0,0))])
# --- Pool de seletores: cada estilo de animacao usa UMA vaga. Quem acrescenta um pack nao precisa de mexer no ESP.
# Vagas 1-16 mantem os FormIDs historicos (efeito 0x800+n-1, habilidade 0x810+n-1); 17-64 usam 0x1000/0x1100.
SLOTS=64
def slot_ids(n):
    if n<=16: return 0x800+n-1, 0x810+n-1
    return 0x1000+(n-17), 0x1100+(n-17)
LEGACY={1:'Unarmed Style 1',2:'Unarmed Style 2',3:'Unarmed Style 3'}   # nomes das 3 vagas da v0.1-0.4.1 (registos identicos)
mg=[];sp=[]
for n in range(1,SLOTS+1):
    eff,spl=slot_ids(n)
    if n in LEGACY: fx,ab,name=f'ASL_Unarmed_Sel{n}_FX',f'ASL_Unarmed_Sel{n}_Ability',f'AnimStance {LEGACY[n]}'
    else:           fx,ab,name=f'ASL_Slot{n}_FX',f'ASL_Slot{n}_Ability',f'AnimStance Selector {n}'
    mg.append(mgef(eff,fx,name))
    sp.append(spel(spl,ab,name,eff))
groups=[grp(b'MGEF',mg),grp(b'SPEL',sp)]
nrec=len(mg)+len(sp)+2   # registos + 2 grupos (MGEF, SPEL)
hedr=struct.pack('<fII',1.7,nrec,0x1200)
tes4_subs=[sub(b'HEDR',hedr),sub(b'CNAM',z('AnimStanceLE')),sub(b'SNAM',z('AnimStance LE - selector de animacoes')),sub(b'MAST',z('Skyrim.esm')),sub(b'DATA',b'\0'*8)]
tes4=rec(b'TES4',0,tes4_subs)
os.makedirs(OUT,exist_ok=True)
open(os.path.join(OUT,PLUG),'wb').write(tes4+b''.join(groups))

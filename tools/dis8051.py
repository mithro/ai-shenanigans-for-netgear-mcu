#!/usr/bin/env python3
"""Small 8051 disassembler.

usage: dis8051.py FILE DELTA START END     (all hex)

DELTA is (file offset - code address).  For a GS105PE flash image that is 2 for
the shared window (0x0000-0x3fff) and (BANK-1)*0xc000 for banked code.
"""
import sys
def dis(b,p,pc):
    o=b[p]; g=lambda i:b[p+i] if p+i<len(b) else 0
    r8=lambda n:(pc+n+(g(n-1)^128)-128)&0xffff
    lo=o&15; hi=o>>4
    def src(): return ('#%02x'%g(1),2) if lo==4 else ('%02x'%g(1),2) if lo==5 else ('@R%d'%(lo-6),1) if lo<8 else ('R%d'%(lo-8),1)
    bit=lambda v:'%02x.%d'%((v&0xf8) if v>=128 else 0x20+(v>>3),v&7)
    if lo==1: return ('ACALL' if hi&1 else 'AJMP')+' %04x'%(((pc+2)&0xf800)|((o>>5)<<8)|g(1)),2
    if lo>=4 and hi in(2,3,4,5,6,9,12,14,15,0,1,7,8,10,11,13):
        if hi in(2,3,4,5,6,9):
            s,n=src(); return {2:'ADD',3:'ADDC',4:'ORL',5:'ANL',6:'XRL',9:'SUBB'}[hi]+' A,'+s,n
        if hi in(0,1):
            m='DEC' if hi else 'INC'
            if lo==4:return m+' A',1
            s,n=src(); return m+' '+s,n
        if hi==7:
            if lo==4:return 'MOV A,#%02x'%g(1),2
            if lo==5:return 'MOV %02x,#%02x'%(g(1),g(2)),3
            s,_=src(); return 'MOV %s,#%02x'%(s,g(1)),2
        if hi==8:
            if lo==4:return 'DIV AB',1
            if lo==5:return 'MOV %02x,%02x'%(g(2),g(1)),3
            s,_=src(); return 'MOV %02x,%s'%(g(1),s),2
        if hi==10:
            if lo==4:return 'MUL AB',1
            if lo==5:return '???A5',1
            s,_=src(); return 'MOV %s,%02x'%(s,g(1)),2
        if hi==11:
            if lo==4:return 'CJNE A,#%02x,%04x'%(g(1),r8(3)),3
            if lo==5:return 'CJNE A,%02x,%04x'%(g(1),r8(3)),3
            s,_=src(); return 'CJNE %s,#%02x,%04x'%(s,g(1),r8(3)),3
        if hi==12:
            if lo==4:return 'SWAP A',1
            s,n=src(); return 'XCH A,'+s,n
        if hi==13:
            if lo==4:return 'DA A',1
            if lo==5:return 'DJNZ %02x,%04x'%(g(1),r8(3)),3
            s,_=src()
            return ('XCHD A,'+s,1) if lo<8 else ('DJNZ %s,%04x'%(s,r8(2)),2)
        if hi==14:
            if lo==4:return 'CLR A',1
            s,n=src(); return 'MOV A,'+s,n
        if hi==15:
            if lo==4:return 'CPL A',1
            s,n=src(); return 'MOV '+s+',A',n
    B={0x10:'JBC',0x20:'JB',0x30:'JNB'}
    if o in B:return '%s %s,%04x'%(B[o],bit(g(1)),r8(3)),3
    J={0x40:'JC',0x50:'JNC',0x60:'JZ',0x70:'JNZ',0x80:'SJMP'}
    if o in J:return '%s %04x'%(J[o],r8(2)),2
    w=g(1)<<8|g(2)
    if o in(2,0x12):return ('LCALL' if o>2 else 'LJMP')+' %04x'%w,3
    if o==0x90:return 'MOV DPTR,#%04x'%w,3
    D={0x42:'ORL',0x52:'ANL',0x62:'XRL'}
    if o in D:return '%s %02x,A'%(D[o],g(1)),2
    if o-1 in D:return '%s %02x,#%02x'%(D[o-1],g(1),g(2)),3
    C={0x72:'ORL C,',0xa0:'ORL C,/',0x82:'ANL C,',0xb0:'ANL C,/',0xa2:'MOV C,',0xb2:'CPL ',0xc2:'CLR ',0xd2:'SETB '}
    if o in C:return C[o]+bit(g(1)),2
    if o==0x92:return 'MOV %s,C'%bit(g(1)),2
    if o==0xc0:return 'PUSH %02x'%g(1),2
    if o==0xd0:return 'POP %02x'%g(1),2
    S={0:'NOP',3:'RR A',0x13:'RRC A',0x23:'RL A',0x33:'RLC A',0x22:'RET',0x32:'RETI',0x73:'JMP @A+DPTR',0x83:'MOVC A,@A+PC',0x93:'MOVC A,@A+DPTR',0xa3:'INC DPTR',0xb3:'CPL C',0xc3:'CLR C',0xd3:'SETB C',0xe0:'MOVX A,@DPTR',0xe2:'MOVX A,@R0',0xe3:'MOVX A,@R1',0xf0:'MOVX @DPTR,A',0xf2:'MOVX @R0,A',0xf3:'MOVX @R1,A'}
    return S.get(o,'DB %02x'%o),1
if __name__=='__main__':
    b=open(sys.argv[1],'rb').read(); base=int(sys.argv[2],16)  # file offset - pc
    pc=int(sys.argv[3],16); end=int(sys.argv[4],16)
    if pc+base<0 or end+base>len(b): sys.exit('dis8051: range is outside the file')
    while pc<end:
        t,n=dis(b,pc+base,pc)
        if pc+base+n>len(b): t='(cut off by the end of the file)'
        print('%04x %-8s %s'%(pc,b[pc+base:pc+base+n].hex(),t)); pc+=n

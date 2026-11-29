import struct
def _f(x,y,z): return (x&y)|(~x&z)
def _g(x,y,z): return (x&y)|(x&z)|(y&z)
def _h(x,y,z): return x^y^z
def _l(x,n): x&=0xffffffff; return ((x<<n)|(x>>(32-n)))&0xffffffff
def md4(m):
    ml=len(m)*8; m+=b'\x80'; m+=b'\x00'*((56-len(m)%64)%64); m+=struct.pack('<Q',ml)
    a,b,c,d=0x67452301,0xefcdab89,0x98badcfe,0x10325476
    for i in range(0,len(m),64):
        X=struct.unpack('<16I',m[i:i+64]); A,B,C,D=a,b,c,d
        for k,s in zip(range(16),[3,7,11,19]*4):
            r=[A,B,C,D]; idx=(-k)%4
            A,B,C,D=A,B,C,D
        # straightforward rounds
        A,B,C,D=a,b,c,d
        def r1(a,b,c,d,k,s): return _l(a+_f(b,c,d)+X[k],s)
        def r2(a,b,c,d,k,s): return _l(a+_g(b,c,d)+X[k]+0x5a827999,s)
        def r3(a,b,c,d,k,s): return _l(a+_h(b,c,d)+X[k]+0x6ed9eba1,s)
        for k in range(0,16,4):
            A=r1(A,B,C,D,k,3); D=r1(D,A,B,C,k+1,7); C=r1(C,D,A,B,k+2,11); B=r1(B,C,D,A,k+3,19)
        for k in range(4):
            A=r2(A,B,C,D,k,3); D=r2(D,A,B,C,k+4,5); C=r2(C,D,A,B,k+8,9); B=r2(B,C,D,A,k+12,13)
        for k in (0,2,1,3):
            A=r3(A,B,C,D,k,3); D=r3(D,A,B,C,k+8,9); C=r3(C,D,A,B,k+4,11); B=r3(B,C,D,A,k+12,15)
        a=(a+A)&0xffffffff; b=(b+B)&0xffffffff; c=(c+C)&0xffffffff; d=(d+D)&0xffffffff
    return struct.pack('<4I',a,b,c,d)
def file_id(ns,name):
    return struct.unpack('<i', md4(b's\0\0\0' + (ns+name).encode())[:4])[0]
if __name__=='__main__':
    assert md4(b'').hex()=='31d6cfe0d16ae931b73c59d7e0c089c0', md4(b'').hex()
    assert md4(b'abc').hex()=='a448017aaf21d8525fc10ae87aa6729d'
    print('md4 ok', file_id('UnityEngine.UI','Image'))

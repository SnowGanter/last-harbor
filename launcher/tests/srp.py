"""Independent value for the unit test: v = 7^SHA1(salt|SHA1(USER:PASS)) mod N, little endian. python srp.py > <tests folder>/srp.txt"""
import hashlib
N=int('894B645E89E1535BBDAD5B8B290650530801B18EBFBF5E8FAB3C82872A3E9BB7',16);s=bytes(range(1,33))
x=int.from_bytes(hashlib.sha1(s+hashlib.sha1(b'TEST:SECRET1').digest()).digest(),'little');print(pow(7,x,N).to_bytes(32,'little').hex().upper())

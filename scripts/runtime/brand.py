"""Set the private desktop runtime's own product metadata, icon and normal-user manifest."""
from pathlib import Path
import ctypes as c
from ctypes import wintypes as w
import struct

root = Path(__file__).resolve().parents[2]
target = root/'runtime/Desktop.exe'
source = root/'runtime/source.tmp'
brand = root/'runtime/brand.tmp.exe'
kernel = c.WinDLL('kernel32',use_last_error=True)
def api(name, result, *args):
    fn = getattr(kernel,name)
    fn.argtypes = args
    fn.restype = result
    return fn
ptr = c.c_void_p
load = api('LoadLibraryExW',ptr,w.LPCWSTR,ptr,w.DWORD)
find = api('FindResourceW',ptr,ptr,ptr,ptr)
load_res = api('LoadResource',ptr,ptr,ptr)
lock = api('LockResource',ptr,ptr)
size = api('SizeofResource',w.DWORD,ptr,ptr)
begin = api('BeginUpdateResourceW',ptr,w.LPCWSTR,w.BOOL)
write = api('UpdateResourceW',w.BOOL,ptr,ptr,ptr,w.WORD,ptr,w.DWORD)
end = api('EndUpdateResourceW',w.BOOL,ptr,w.BOOL)
release = api('FreeLibrary',w.BOOL,ptr)
lang_cb = c.WINFUNCTYPE(w.BOOL,ptr,ptr,ptr,w.WORD,ptr)
name_cb = c.WINFUNCTYPE(w.BOOL,ptr,ptr,ptr,ptr)
enum_lang = api('EnumResourceLanguagesW',w.BOOL,ptr,ptr,ptr,lang_cb,ptr)
enum_name = api('EnumResourceNamesW',w.BOOL,ptr,ptr,name_cb,ptr)

def resources(exe, types):
    module=load(str(exe),None,2)
    if not module: raise c.WinError(c.get_last_error())
    entries={}
    @lang_cb
    def language(mod,kind,name,lang,unused):
        handle=find(mod,name,kind)
        entries[kind,name,lang]=c.string_at(lock(load_res(mod,handle)),size(mod,handle))
        return True
    @name_cb
    def resource(mod,kind,name,unused):
        if name <= 65535: enum_lang(mod,kind,name,language,None)
        return True
    for kind in types: enum_name(module,kind,resource,None)
    release(module)
    return entries

if target.parent.resolve() != root/'runtime' or target.is_symlink():
    raise RuntimeError('Unexpected runtime location')
old=resources(source,[3,14,16,24])
new=resources(brand,[3,14,16,24])
if not any(k[0]==24 and b'asInvoker' in v for k,v in new.items()):
    raise RuntimeError('Missing standard desktop application manifest')
# Use a fresh local executable for packaging. Discard the source package's
# Authenticode certificate because it does not sign this personal build.
raw=bytearray(source.read_bytes())
pe=struct.unpack_from('<I',raw,60)[0]
optional=pe+24
directory=optional+(112 if struct.unpack_from('<H',raw,optional)[0]==523 else 96)
offset,length=struct.unpack_from('<II',raw,directory+32)
if offset and length and offset+length==len(raw): del raw[offset:]
struct.pack_into('<II',raw,directory+32,0,0)
temp=target.with_name('PersonalBuild.tmp')
temp.write_bytes(raw)
update=begin(str(temp),False)
if not update: raise c.WinError(c.get_last_error())
try:
    for key in old.keys()-new.keys():
        if not write(update,*key,None,0): raise c.WinError(c.get_last_error())
    for key,value in new.items():
        if not write(update,*key,value,len(value)): raise c.WinError(c.get_last_error())
except Exception:
    end(update,True)
    raise
if not end(update,False): raise c.WinError(c.get_last_error())
temp.replace(target)
source.unlink()
brand.unlink()


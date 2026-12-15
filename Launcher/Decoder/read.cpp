#include "unitycrunch.h"
#include "bcn.h"
extern "C" __declspec(dllexport) int readIcon(const uint8_t* src, unsigned length, uint32_t* bgra) {
    void* raw=nullptr;
    unsigned size=0;
    bool ok=unity_crunch_unpack_level(src,length,1,&raw,&size);
    if(ok && size==256*256) ok=decode_bc3((uint8_t*)raw,256,256,bgra)!=0;
    else ok=false;
    delete[] (uint8_t*)raw;
    return ok;
}

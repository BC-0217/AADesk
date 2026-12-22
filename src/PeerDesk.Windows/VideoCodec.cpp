// Optional x64 sidecar. One synchronous, low latency Media Foundation transform per direction.
#define NOMINMAX
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mferror.h>
#include <wmcodecdsp.h>
#include <codecapi.h>
#include <wrl/client.h>
#include <algorithm>
#include <vector>
#include <cstring>
using Microsoft::WRL::ComPtr;
#define HR(expr) do{HRESULT result=(expr);if(FAILED(result))return result;}while(0)
struct Codec {
    ComPtr<IMFTransform> transform;
    int w,h,rows; bool encode; LONGLONG time=0;
    ComPtr<IMFMediaType> raw,video;
    HRESULT Init(int width,int height,bool compression){
        w=width;h=height;rows=(height+15)&~15;encode=compression;
        HR(CoCreateInstance(encode?CLSID_CMSH264EncoderMFT:CLSID_CMSH264DecoderMFT,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&transform)));
        ComPtr<IMFAttributes> attrs;
        if(SUCCEEDED(transform->GetAttributes(&attrs)))attrs->SetUINT32(MF_LOW_LATENCY,TRUE);
        ComPtr<ICodecAPI> api;
        if(SUCCEEDED(transform.As(&api))){
            VARIANT v={};v.vt=VT_BOOL;v.boolVal=VARIANT_TRUE;
            api->SetValue(&CODECAPI_AVLowLatencyMode,&v);
            if(encode){
                v.vt=VT_UI4;v.ulVal=0;api->SetValue(&CODECAPI_AVEncMPVDefaultBPictureCount,&v);
                v.ulVal=30;api->SetValue(&CODECAPI_AVEncMPVGOPSize,&v);
                v.ulVal=20;api->SetValue(&CODECAPI_AVEncCommonQualityVsSpeed,&v);
            }
        }
        HR(MFCreateMediaType(&video));HR(MFCreateMediaType(&raw));
        for(auto type:{video.Get(),raw.Get()}){
            HR(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));
            HR(type->SetGUID(MF_MT_SUBTYPE,type==video.Get()?MFVideoFormat_H264:MFVideoFormat_NV12));
            HR(type->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive));
            HR(MFSetAttributeSize(type,MF_MT_FRAME_SIZE,w,h));
            HR(MFSetAttributeRatio(type,MF_MT_FRAME_RATE,30,1));
            HR(MFSetAttributeRatio(type,MF_MT_PIXEL_ASPECT_RATIO,1,1));
        }
        HR(video->SetUINT32(MF_MT_AVG_BITRATE,w>=1600?10000000:5500000));
        HR(video->SetUINT32(MF_MT_MPEG2_PROFILE,eAVEncH264VProfile_Base));
        if(encode){
            HR(transform->SetOutputType(0,video.Get(),0));HR(transform->SetInputType(0,raw.Get(),0));
        }else{
            HR(transform->SetInputType(0,video.Get(),0));HR(OutputFormat());
        }
        HR(transform->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING,0));
        return transform->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM,0);
    }
    HRESULT OutputFormat(){
        for(DWORD i=0;i<32;i++){
            ComPtr<IMFMediaType> type;HR(transform->GetOutputAvailableType(0,i,&type));
            GUID g;HR(type->GetGUID(MF_MT_SUBTYPE,&g));if(g!=MFVideoFormat_NV12)continue;
            UINT32 width,height;HR(MFGetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,&width,&height));
            if(width!=UINT(w)||height<UINT(h)||height>UINT((h+15)&~15))return E_INVALIDARG;
            rows=height;return transform->SetOutputType(0,type.Get(),0);
        }
        return E_FAIL;
    }
    static BYTE clamp(int v){return BYTE(std::min(255,std::max(0,v)));}
    void ToNV(const BYTE* src,int stride,BYTE* dest){
        BYTE* uv=dest+w*h;
        for(int y=0;y<h;y+=2){
            for(int x=0;x<w;x+=2){
                int r=0,g=0,b=0;
                for(int i=0;i<2;i++)for(int j=0;j<2;j++){
                    auto p=src+(y+i)*stride+(x+j)*4;
                    dest[(y+i)*w+x+j]=BYTE(((66*p[2]+129*p[1]+25*p[0]+128)>>8)+16);
                    r+=p[2];g+=p[1];b+=p[0];
                }
                *uv++=clamp(((-38*r-74*g+112*b+512)>>10)+128);
                *uv++=clamp(((112*r-94*g-18*b+512)>>10)+128);
            }
        }
    }
    void FromNV(const BYTE* src,BYTE* dest,int stride){
        for(int y=0;y<h;y++){
            auto uv=src+w*(rows-y+y/2);auto p=dest+stride*y;
            for(int x=0;x<w;x++){
                int c=298*(int(*src++)-16)+128,d=int(uv[x&~1])-128,e=int(uv[x|1])-128;
                *p++=clamp((c+516*d)>>8);*p++=clamp((c-100*d-208*e)>>8);*p++=clamp((c+409*e)>>8);*p++=255;
            }
        }
    }
    static HRESULT Sample(DWORD size,IMFSample** sample,IMFMediaBuffer** buf){
        HR(MFCreateSample(sample));HR(MFCreateMemoryBuffer(size,buf));return (*sample)->AddBuffer(*buf);
    }
    HRESULT Step(BYTE* pixels,int stride,BYTE* compressed,int* length){
        if(!pixels||!compressed||!length||stride<w*4||stride>8192||*length<=0||*length>524000)return E_INVALIDARG;
        DWORD n=encode?w*h*3/2:*length;
        ComPtr<IMFSample> input;ComPtr<IMFMediaBuffer> in;HR(Sample(n,&input,&in));
        BYTE* p=nullptr;HR(in->Lock(&p,nullptr,nullptr));
        if(encode)ToNV(pixels,stride,p);else memcpy(p,compressed,n);
        HR(in->Unlock());HR(in->SetCurrentLength(n));
        HR(input->SetSampleTime(time));HR(input->SetSampleDuration(333333));time+=333333;
        HR(transform->ProcessInput(0,input.Get(),0));
        for(int attempt=0;attempt<2;attempt++){
            MFT_OUTPUT_STREAM_INFO info={};HR(transform->GetOutputStreamInfo(0,&info));
            ComPtr<IMFSample> output;ComPtr<IMFMediaBuffer> out;
            if(!(info.dwFlags&MFT_OUTPUT_STREAM_PROVIDES_SAMPLES)){
                if(info.cbSize>8388608)return E_INVALIDARG;
                HR(Sample(std::max<DWORD>(info.cbSize,encode?4194304:w*rows*3/2),&output,&out));
            }
            MFT_OUTPUT_DATA_BUFFER data={};data.pSample=output.Get();DWORD status=0;
            HRESULT result=transform->ProcessOutput(0,1,&data,&status);
            if(data.pEvents)data.pEvents->Release();
            if(data.pSample!=output.Get())output.Attach(data.pSample);
            if(result==MF_E_TRANSFORM_STREAM_CHANGE&&!encode){HR(OutputFormat());continue;}
            if(FAILED(result))return result;
            if(!output||(data.dwStatus&MFT_OUTPUT_DATA_BUFFER_INCOMPLETE))return E_FAIL;
            out.Reset();HR(output->ConvertToContiguousBuffer(&out));DWORD used=0;
            HR(out->GetCurrentLength(&used));
            if(encode?(used==0||used>DWORD(*length)):used!=DWORD(w*rows*3/2))return E_INVALIDARG;
            HR(out->Lock(&p,nullptr,nullptr));
            if(encode){memcpy(compressed,p,used);*length=used;}else FromNV(p,pixels,stride);
            return out->Unlock();
        }
        return E_FAIL;
    }
};
#define API extern "C" __declspec(dllexport) HRESULT __stdcall
API CreateVideo(int w,int h,int encode,Codec** result){
    if(!result||w<64||h<64||w>1920||h>1080||w%16||h%2)return E_INVALIDARG;
    *result=nullptr;static HRESULT started=MFStartup(MF_VERSION,MFSTARTUP_LITE);
    if(FAILED(started))return started;
    Codec* c=new(std::nothrow) Codec();if(!c)return E_OUTOFMEMORY;
    HRESULT hr=c->Init(w,h,encode!=0);if(FAILED(hr))delete c;else *result=c;return hr;
}
API VideoStep(Codec* c,BYTE* pixels,int stride,BYTE* compressed,int* length){
    return c?c->Step(pixels,stride,compressed,length):E_INVALIDARG;
}
API ReleaseVideo(Codec* c){delete c;return S_OK;}

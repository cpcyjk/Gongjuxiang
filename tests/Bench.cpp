// Standalone D3D11 benchmark. No hooks or access to other programs' memory.
#include <windows.h>
#include <d3d11.h>
#include <cstdio>
#include <cstdlib>
#include <cmath>
#include <vector>
#include <algorithm>
static long long tick(){LARGE_INTEGER q;QueryPerformanceCounter(&q);return q.QuadPart;}
static double freq;
static double elapsed(long long t){return (tick()-t)*1000/freq;}
static DWORD worker;
static HWND hud;
static BOOL CALLBACK Find(HWND w,LPARAM){
 DWORD pid; GetWindowThreadProcessId(w,&pid);
 if(pid==worker&&IsWindowVisible(w)){
 wchar_t s[80];GetWindowTextW(w,s,80);
 if(wcsstr(s,L"帧率监测")){hud=w;return FALSE;}}
 return TRUE;
}
static bool scan(){hud=NULL;EnumWindows(Find,0);return hud!=NULL;}
static void pump(){
 MSG m;while(PeekMessageW(&m,NULL,0,0,PM_REMOVE)){TranslateMessage(&m);DispatchMessageW(&m);}
}
static bool present=true;
static LRESULT CALLBACK Proc(HWND w,UINT m,WPARAM p,LPARAM q){
 if(m==WM_CLOSE){present=false;return 0;}
 return DefWindowProcW(w,m,p,q);
}
int main(int argc,char** argv){
 if(argc<3)return 1;
 worker=(DWORD)atoi(argv[1]); int rate=atoi(argv[2]); if(rate<10||rate>500)return 2;
 SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
 LARGE_INTEGER f;QueryPerformanceFrequency(&f);freq=f.QuadPart;
 HINSTANCE inst=GetModuleHandleW(NULL);WNDCLASSW c={};c.lpfnWndProc=Proc;c.hInstance=inst;c.lpszClassName=L"GXBench";RegisterClassW(&c);
 HWND hwnd=CreateWindowW(c.lpszClassName,L"工具箱 · D3D11 呈现验证",WS_OVERLAPPEDWINDOW,60,70,840,510,NULL,NULL,inst,NULL);
 if(!hwnd)return 3;
 DXGI_SWAP_CHAIN_DESC sd={}; sd.BufferCount=2;sd.BufferDesc.Format=DXGI_FORMAT_R8G8B8A8_UNORM;
 sd.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;sd.OutputWindow=hwnd;sd.SampleDesc.Count=1;sd.Windowed=TRUE;sd.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;
 IDXGISwapChain *swap=0;ID3D11Device *device=0;ID3D11DeviceContext *ctx=0;
 HRESULT hr=D3D11CreateDeviceAndSwapChain(NULL,D3D_DRIVER_TYPE_HARDWARE,NULL,0,NULL,0,D3D11_SDK_VERSION,&sd,&swap,&device,NULL,&ctx);
 if(FAILED(hr)){printf("creation_failed=%lx\n",hr);return 4;}
 ID3D11Texture2D* buffer=0;ID3D11RenderTargetView *view=0;
 swap->GetBuffer(0,__uuidof(ID3D11Texture2D),(void**)&buffer);if(!buffer)return 5;
 device->CreateRenderTargetView(buffer,NULL,&view);if(!view)return 6;
 ShowWindow(hwnd,SW_NORMAL);SetForegroundWindow(hwnd);pump();Sleep(100);
 printf("bench pid=%lu worker=%lu dpi=%u rate=%d foreground=%d freq=%.0f\n",GetCurrentProcessId(),worker,GetDpiForWindow(hwnd),rate,GetForegroundWindow()==hwnd,freq);
 timeBeginPeriod(1);
 auto start=tick(),due=start;double visible=-1,hidden=-1,back=-1,move=-1,fullscreen=-1;
 bool moved=false,minimized=false,resumed=false,borderless=false;
 bool through=false,styles=false;int focusLost=0,failed=0;std::vector<long long> frames;
 long long tMove=0,tMin=0,tResume=0,tBorder=0;
 while(present&&elapsed(start)<12500){
  pump();double ms=elapsed(start);
  if(ms>=6700&&!moved){SetWindowPos(hwnd,0,165,130,944,590,SWP_NOZORDER);moved=true;tMove=tick();}
  if(ms>=7800&&!minimized){ShowWindow(hwnd,SW_MINIMIZE);minimized=true;tMin=tick();}
  if(minimized&&!resumed){
   if(!scan()&&hidden<0)hidden=elapsed(tMin);
   if(ms<8850){Sleep(10);continue;}
   ShowWindow(hwnd,SW_RESTORE);SetForegroundWindow(hwnd);tResume=tick();due=tResume;resumed=true;
  }
  if(ms>=11000&&!borderless){
    SetWindowLongPtrW(hwnd,GWL_STYLE,WS_POPUP|WS_VISIBLE);
    SetWindowPos(hwnd,HWND_TOP,0,0,GetSystemMetrics(SM_CXSCREEN),GetSystemMetrics(SM_CYSCREEN),SWP_FRAMECHANGED);
    borderless=true;tBorder=tick();
  }
  FLOAT rgb[4]={.055f,.12f+float(.03*sin(ms/380.)),.19f,1.f};
  for(int j=0;j<12;j++){rgb[0]+=.002f;ctx->ClearRenderTargetView(view,rgb);}
  auto before=tick();
  hr=swap->Present(0,0); if(hr==S_OK){if(ms>1200&&ms<6650)frames.push_back(before);}else failed++;
  if(GetForegroundWindow()!=hwnd)focusLost++;
  if(worker&&scan()){
    if(visible<0)visible=elapsed(start);
    if(resumed&&back<0)back=elapsed(tResume);
    RECT h;GetWindowRect(hud,&h);POINT origin={0,0};ClientToScreen(hwnd,&origin);
    int pad=MulDiv(16,GetDpiForWindow(hwnd),96);
    if(abs(h.left-origin.x-pad)<=2&&abs(h.top-origin.y-pad)<=2){
      if(moved&&move<0)move=elapsed(tMove);
      if(borderless&&fullscreen<0)fullscreen=elapsed(tBorder);
    }
    POINT pt={h.left+30,h.top+30};
    if(WindowFromPoint(pt)==hwnd)through=true;
    long ex=GetWindowLongW(hud,GWL_EXSTYLE);if((ex&0x080800a0)==0x080800a0)styles=true;
  }
  due+=(long long)(freq/rate);
  if(tick()-due>freq/10)due=tick();
  while(tick()<due){if(due-tick()>freq*.0015)Sleep(1);else SwitchToThread();}
 }
 timeEndPeriod(1);DestroyWindow(hwnd);long long stop=tick();while(worker&&scan()&&elapsed(stop)<2200)Sleep(10);
 printf("visible_ms=%.1f move_ms=%.1f hide_minimized_ms=%.1f resume_ms=%.1f borderless_ms=%.1f exit_hide_ms=%.1f passThrough=%d styles=%d focusLostFrames=%d failed=%d\n",visible,move,hidden,back,fullscreen,elapsed(stop),through,styles,focusLost,failed);
 if(frames.size()>100){
 std::vector<double> d;for(size_t i=1;i<frames.size();i++)d.push_back((frames[i]-frames[i-1])*1000/freq);
 std::sort(d.begin(),d.end()); double mean=(frames.back()-frames.front())*1000/freq/d.size();
 printf("reference samples=%zu fps=%.4f mean_ms=%.4f low=%.4f\n",d.size(),1000/mean,mean,1000/d[(size_t)ceil(.99*d.size())-1]);
 char fn[100];sprintf(fn,"frames-%lu-%d.csv",worker,rate);
 FILE *file=fopen(fn,"w");if(file){fprintf(file,"%.0f\n",freq);for(auto v:frames)fprintf(file,"%lld\n",v);fclose(file);}
 }
 view->Release();buffer->Release();swap->Release();ctx->Release();device->Release();
 return 0;
}

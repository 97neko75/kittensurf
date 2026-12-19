#include "quickjs/quickjs.h"
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <time.h>
#ifdef _WIN32
#include <windows.h>
#define API __declspec(dllexport)
static uint64_t now(void){return GetTickCount64();}
#else
#define API __attribute__((visibility("default")))
static uint64_t now(void){struct timespec t;clock_gettime(CLOCK_MONOTONIC,&t);return t.tv_sec*1000ULL+t.tv_nsec/1000000;}
#endif
typedef struct handle { JSValue value; struct handle *next; int keep; } Handle;
typedef Handle *(*Dispatch)(int,int,JSValue*);
typedef struct {JSRuntime* rt;JSContext* c;Handle *head;Dispatch call;uint64_t deadline;char *error;int count;unsigned polls,limit;JSValue modules;int scan;} Vm;
static int interrupt(JSRuntime*r,void*p){Vm*v=p;return ++v->polls>v->limit || v->count>60000 || now()>v->deadline;}
static void message(Vm*v,JSValue x){
 const char*s=JS_ToCString(v->c,x);free(v->error);v->error=strdup(s?s:"QuickJS exception");if(s)JS_FreeCString(v->c,s);
}
static Handle* box(Vm*v,JSValue x){
 if(JS_IsException(x)){JSValue e=JS_GetException(v->c);message(v,e);JS_FreeValue(v->c,e);return NULL;}
 if(v->count>=200000){JS_FreeValue(v->c,x);return NULL;}
 Handle*h=malloc(sizeof(*h));if(!h){JS_FreeValue(v->c,x);return NULL;}
 *h=(Handle){x,v->head,0};v->head=h;v->count++;return h;
}
static JSValue invoke(JSContext*c,JSValueConst self,int argc,JSValueConst *args,int id){
 Vm*v=JS_GetContextOpaque(c);Handle*h=v->call(id,argc,args);
 if(!h)return JS_ThrowInternalError(c,"DOM call failed");
 return JS_DupValue(c,h->value);
}
static JSModuleDef* load(JSContext*c,const char*name,void*data){
 Vm*v=data;JSValue src=JS_GetPropertyStr(c,v->modules,name);
 if(v->scan){JS_SetPropertyStr(c,v->modules,name,JS_TRUE);JS_FreeValue(c,src);src=JS_NewString(c,"");}
 if(!JS_IsString(src)){JS_FreeValue(c,src);JS_ThrowReferenceError(c,"Module not loaded: %s",name);return NULL;}
 size_t len;const char*text=JS_ToCStringLen(c,&len,src);
 JSValue mod=text?JS_Eval(c,text,len,name,JS_EVAL_TYPE_MODULE|JS_EVAL_FLAG_COMPILE_ONLY):JS_EXCEPTION;
 if(text)JS_FreeCString(c,text);JS_FreeValue(c,src);if(JS_IsException(mod))return NULL;
 JSModuleDef*m=JS_VALUE_GET_PTR(mod);JS_FreeValue(c,mod);return m;
}
static void rejection(JSContext*c,JSValueConst promise,JSValueConst reason,JS_BOOL handled,void*data){
 Vm*v=data;JSValue args[2]={promise,reason};v->call(handled?-2:-1,2,args);
}
API Vm*q_new(Dispatch cb){
 Vm*v=calloc(1,sizeof(*v));if(!v)return NULL;
 v->rt=JS_NewRuntime();if(!v->rt){free(v);return NULL;}
 JS_SetMemoryLimit(v->rt,128*1024*1024);JS_SetMaxStackSize(v->rt,320*1024);
 v->c=JS_NewContext(v->rt);if(!v->c){JS_FreeRuntime(v->rt);free(v);return NULL;}
 JS_SetContextOpaque(v->c,v);v->call=cb;v->limit=2048;v->deadline=now()+5000;
 JS_SetHostPromiseRejectionTracker(v->rt,rejection,v);
 JS_SetInterruptHandler(v->rt,interrupt,v);
 v->modules=JS_NewObjectProto(v->c,JS_NULL);JS_SetModuleLoaderFunc(v->rt,NULL,load,v);
 return v;
}
API void q_begin(Vm*v,int limit){v->limit=limit;v->polls=0;v->deadline=now()+5000;JS_UpdateStackTop(v->rt);}
API void q_keep(Handle*h){h->keep=1;}
API void q_sweep(Vm*v){
 Handle**at=&v->head;while(*at){Handle*h=*at;if(h->keep){h->keep=0;at=&h->next;}else{*at=h->next;JS_FreeValue(v->c,h->value);free(h);v->count--;}}
}
API void q_close(Vm*v){
 for(Handle*h=v->head;h;h=h->next)h->keep=0;
 q_sweep(v);JS_FreeValue(v->c,v->modules);JS_FreeContext(v->c);JS_FreeRuntime(v->rt);free(v->error);free(v);
}
API const char*q_error(Vm*v){return v->error?v->error:"QuickJS handle limit";}
API Handle*q_eval(Vm*v,const char*s,int len,const char*file,int mode){
 if(mode==2)v->scan=1;
 JSValue x=JS_Eval(v->c,s,len,file,mode==2?JS_EVAL_TYPE_MODULE|JS_EVAL_FLAG_COMPILE_ONLY:mode);
 if(mode==2){if(JS_IsException(x))x=JS_GetException(v->c);JS_FreeValue(v->c,x);x=JS_JSONStringify(v->c,v->modules,JS_UNDEFINED,JS_UNDEFINED);}
 return box(v,x);
}
API void q_source(Vm*v,const char*url,const char*src){JS_SetPropertyStr(v->c,v->modules,url,JS_NewString(v->c,src));}
API Handle*q_value(Vm*v,int type,const char*s,int n,double d){
 JSContext*c=v->c;JSValue x=JS_UNDEFINED;
 switch(type){case 1:x=JS_NULL;break;case 2:x=JS_NewBool(c,d!=0);break;case 3:x=JS_NewFloat64(c,d);break;
 case 4:x=JS_NewStringLen(c,s,n);break;case 5:x=JS_GetGlobalObject(c);break;case 6:x=JS_NewObject(c);break;
 case 7:x=JS_NewCFunctionMagic(c,invoke,s,0,JS_CFUNC_generic_magic,n);break;}
 return box(v,x);
}
API Handle*q_arg(Vm*v,JSValue*args,int i){return box(v,JS_DupValue(v->c,args[i]));}
API Handle*q_get(Vm*v,Handle*h,const char*key){return box(v,JS_GetPropertyStr(v->c,h->value,key));}
API int q_set(Vm*v,Handle*h,const char*key,Handle*x){int r=JS_SetPropertyStr(v->c,h->value,key,JS_DupValue(v->c,x->value));if(r<0)box(v,JS_EXCEPTION);return r;}
API Handle*q_call(Vm*v,Handle*h,Handle*self,int count,Handle**args){
 JSValue a[32];if(count>32)return NULL;
 for(int i=0;i<count;i++)a[i]=args[i]->value;
 return box(v,JS_Call(v->c,h->value,self?self->value:JS_UNDEFINED,count,a));
}
API int q_jobs(Vm*v){JSContext*c=NULL;int r=JS_ExecutePendingJob(v->rt,&c);if(r<0)box(v,JS_EXCEPTION);return r;}
API int q_kind(Handle*h){return JS_IsObject(h->value)?1:JS_IsBool(h->value)?2:JS_IsString(h->value)?3:JS_IsNull(h->value)||JS_IsUndefined(h->value)?4:0;}
API intptr_t q_id(Handle*h){return (intptr_t)JS_VALUE_GET_PTR(h->value);}
API int q_bool(Vm*v,Handle*h){return JS_ToBool(v->c,h->value);}
API const char*q_text(Vm*v,Handle*h,size_t*len){return JS_ToCStringLen(v->c,len,h->value);}
API void q_free(Vm*v,const char*s){JS_FreeCString(v->c,s);}

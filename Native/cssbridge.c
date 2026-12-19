#include <stdlib.h>
#include <string.h>
#include <libcss/libcss.h>
#include "stylesheet.h"
#include "parse/parse.h"
#include "lex/lex.h"
#ifdef _WIN32
#define API __declspec(dllexport)
#else
#define API __attribute__((visibility("default")))
#endif
typedef void (*Token)(int,int,const char*,int);
typedef struct {Token emit;int count;} Stream;
static css_error event(css_parser_event e,const parserutils_vector*tokens,void*data){
 Stream*s=data;int32_t i=0;const css_token*t;
 if(++s->count>200000)return CSS_NOMEM;
 while(tokens && (t=parserutils_vector_iterate(tokens,&i))){
  if(t->type<CSS_TOKEN_LAST_INTERN && t->idata)
   s->emit(e,t->type,lwc_string_data(t->idata),(int)lwc_string_length(t->idata));
  else s->emit(e,t->type,(const char*)t->data.data,(int)t->data.len);
 }
 s->emit(e,-1,NULL,0);return CSS_OK;
}
API int kc_parse(const char*source,int length,int inline_style,Token emit){
 css_parser*p=NULL;Stream stream={emit,0};
 css_error err=(inline_style?css__parser_create_for_inline_style:css__parser_create)("UTF-8",CSS_CHARSET_DICTATED,&p);
 if(err)return err;
 css_parser_optparams config={.event_handler={event,&stream}};
 err=css__parser_setopt(p,CSS_PARSER_EVENT_HANDLER,&config);
 if(err==CSS_OK)err=css__parser_parse_chunk(p,(const uint8_t*)source,length);
 if(err==CSS_OK||err==CSS_NEEDDATA)err=css__parser_completed(p);
 css__parser_destroy(p);return err;
}
typedef void (*Part)(int,int,int,int,int,const char*,const char*,int,int);
static css_error resolve(void*pw,const char*base,lwc_string*rel,lwc_string**abs){*abs=lwc_string_ref(rel);return CSS_OK;}
API int kc_selectors(const char*src,int len,Part emit){
 css_stylesheet_params params={.params_version=CSS_STYLESHEET_PARAMS_VERSION_1,.level=CSS_LEVEL_3,.charset="UTF-8",.url="about:blank",.resolve=resolve};
 css_stylesheet*sheet=NULL;
 if(css_stylesheet_create(&params,&sheet)!=CSS_OK)return 0;
 int count=0;
 css_error err=css_stylesheet_append_data(sheet,(const uint8_t*)src,len);
 if((err==CSS_NEEDDATA||err==CSS_OK)&&css_stylesheet_data_done(sheet)==CSS_OK){
  css_rule*r=sheet->rule_list;
  if(r && !r->next && r->type==CSS_RULE_SELECTOR){
   count=r->items;
   for(int i=0;i<count;i++){
    css_selector*s=((css_rule_selector*)r)->selectors[i];
    int rank=s->specificity;
    for(int j=0;s;s=s->combinator,j++){
     css_selector_detail*d=&s->data;
     do{
      int nth=d->value_type==CSS_SELECTOR_DETAIL_VALUE_NTH;
      emit(i,j,rank,s->data.comb,d->type|(d->negate?256:0),
       d->qname.name?lwc_string_data(d->qname.name):"",
       !nth && d->value.string?lwc_string_data(d->value.string):"",
       nth?d->value.nth.a:0,nth?d->value.nth.b:0);
     }while((d++)->next);
    }
   }
  }
 }
 css_stylesheet_destroy(sheet);return count;
}

#include "charset/detect.h"
extern size_t kit_token_bytes(const css_lexer *);
typedef void (*SpanToken)(int,int,const char*,int);

/* Keep exact source boundaries for URL edits. Comments must not be folded
 * into the span of the following token. All pointers expire on return. */
API int kc_tokens(const uint8_t *text,int length,SpanToken emit){
 parserutils_inputstream *in=NULL;
 css_lexer *lex=NULL;
 css_lexer_optparams opts={.emit_comments=true};
 int result=1,offset=0;
 if(!text||!emit||length<1)return 1;
 if(parserutils_inputstream_create("UTF-8",CSS_CHARSET_DICTATED,css__charset_extract,&in)!=PARSERUTILS_OK)return 1;
 if(css__lexer_create(in,&lex)!=CSS_OK)goto done;
 if(css__lexer_setopt(lex,CSS_LEXER_EMIT_COMMENTS,&opts)!=CSS_OK)goto done;
 if(parserutils_inputstream_append(in,text,length)!=PARSERUTILS_OK||
    parserutils_inputstream_append(in,NULL,0)!=PARSERUTILS_OK)goto done;
 for(int count=0;count<1200000;count++){
    css_token *t=NULL;
    if(css__lexer_get_token(lex,&t)!=CSS_OK||!t)break;
    if(t->type==CSS_TOKEN_EOF){result=offset==length?0:1;break;}
    size_t size=kit_token_bytes(lex);
    if(!size||size>(size_t)(length-offset))break;
    offset+=(int)size;
    emit(t->type,(int)size,(const char*)t->data.data,(int)t->data.len);
 }
done:
 if(lex)css__lexer_destroy(lex);
 parserutils_inputstream_destroy(in);
 return result;
}

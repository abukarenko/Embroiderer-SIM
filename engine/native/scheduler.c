/* Native peripheral scheduler for the unchanged ARM ELF. All TIM handlers execute in Unicorn. */
#include <stdint.h>
#include <stdlib.h>
#include <math.h>
#include <unicorn/unicorn.h>
#include <unicorn/arm.h>
#define API __declspec(dllexport)
#define T2 0x40000000u
#define T3 0x40000400u
#define GB 0x40010C00u
#define GC 0x40011000u

typedef void (*event_cb)(int, double, double);
typedef struct {
    uint32_t settings, position, motor, between, invert, irq2, irq3, sentinel;
    uint32_t tick, delay, board, status, flush;
} Addresses;
typedef struct {
    double now, phase, rpm;
    uint32_t cycles, stitches, trims;
    int32_t down, mode, trim_on;
} State;
typedef struct {
    uc_engine *uc;
    uc_context *context;
    Addresses a;
    State state;
    double due[2];
    uc_hook hooks[10];
    int hook_count;
    event_cb event;
} Sim;
static uint32_t read32(Sim *s, uint32_t a) { uint32_t v=0; uc_mem_read(s->uc,a,&v,4); return v; }
static uint8_t read8(Sim *s, uint32_t a) { uint8_t v=0; uc_mem_read(s->uc,a,&v,1); return v; }
static void write32(Sim *s,uint32_t a,uint32_t v) { uc_mem_write(s->uc,a,&v,4); }
static double period(Sim *s,uint32_t t) { return fmax(.05,((double)read32(s,t+0x28)+1)*((double)read32(s,t+0x2c)+1)/72.); }
static void mmio(uc_engine *uc, uc_mem_type type, uint64_t a,int size,int64_t value, void *data) {
    (void)uc; (void)type; (void)size;
    Sim *s=data;
    if(a==T2 || a==T3) {
        int i=a==T2?0:1;
        if(!(value&1)) s->due[i]=-1;
        else if(s->due[i]<0) s->due[i]=s->state.now+period(s,(uint32_t)a);
    } else {
        uint32_t old=read32(s,(uint32_t)a-4);
        write32(s,(uint32_t)a-4,(old|((uint32_t)value&65535))&~((uint32_t)value>>16));
    }
}
static void position(Sim *s, double *x,double *y) {
    int32_t steps[2]; float scale[2];
    uc_mem_read(s->uc,s->a.position,steps,sizeof steps); uc_mem_read(s->uc,s->a.settings,scale,sizeof scale);
    *x=steps[0]/fmax(.001,scale[0]); *y=steps[1]/fmax(.001,scale[1]);
}
static void inputs(Sim *s) {
    uint32_t value=read32(s,GB+8);
    uint32_t raw=(uint32_t)s->state.down ^ read8(s,s->a.invert);
    value=(value&~(1u<<15))|(raw?(1u<<15):0);
    write32(s,GB+8,value);
}
static void mechanics(Sim *s,double dt) {
    uint16_t profile[4]; uc_mem_read(s->uc,s->a.settings+110,profile,sizeof profile);
    uint32_t pwm=read32(s,0x40012c34u);
    int cutting=pwm<profile[1] && pwm<=profile[0];
    if(cutting && !s->state.trim_on) {
        double x,y; position(s,&x,&y); s->state.trims++; if(s->event) s->event(1,x,y);
    }
    s->state.trim_on=cutting;
    if(s->state.mode) s->state.down=s->state.mode==2;
    else if(pwm>profile[1] && read8(s,s->a.motor)) {
        double rpm=120+(s->state.rpm-120)*fmin(1,(pwm-profile[1])/fmax(1,(int)profile[3]-(int)profile[1]));
        int before=s->state.down;
        s->state.phase=fmod(s->state.phase+dt*rpm/60000000.,1.);
        s->state.down=s->state.phase>=.46 && s->state.phase<.84;
        if(before && !s->state.down) {
            s->state.cycles++;
            if(read8(s,s->a.between)) {
                double x,y; position(s,&x,&y); s->state.stitches++; if(s->event) s->event(2,x,y);
            }
        }
    } else { s->state.phase=0; s->state.down=0; }
    inputs(s);
}
static uc_err cpu(Sim *s,size_t count) {
    uint32_t pc=0; uc_reg_read(s->uc,UC_ARM_REG_PC,&pc);
    return uc_emu_start(s->uc,pc|1,s->a.sentinel,0,count);
}
static uc_err interrupt(Sim *s,int i) {
    uint32_t t=i==0?T2:T3;
    uint32_t cr=read32(s,t);
    if(!(cr&1)) {s->due[i]=-1;return UC_ERR_OK;}
    uc_err err=uc_context_save(s->uc,s->context); if(err) return err;
    if(i==1) {write32(s,t,cr&~1u);s->due[i]=-1;}
    else s->due[i]=s->state.now+period(s,t);
    write32(s,t+0x10,read32(s,t+0x10)|1);
    uint32_t sp=0x2000f000u, lr=s->a.sentinel|1;
    uc_reg_write(s->uc,UC_ARM_REG_SP,&sp); uc_reg_write(s->uc,UC_ARM_REG_LR,&lr);
    err=uc_emu_start(s->uc,(i==0?s->a.irq2:s->a.irq3)|1,s->a.sentinel,0,50000);
    uint32_t pc=0; uc_reg_read(s->uc,UC_ARM_REG_PC,&pc);
    if(!err && pc!=s->a.sentinel) err=UC_ERR_RESOURCE;
    uc_err restore=uc_context_restore(s->uc,s->context);
    return err?err:restore;
}
static void simple_hook(uc_engine *uc,uint64_t address,uint32_t size,void *data) {
    (void)size;Sim *s=data;
    uint32_t value=address==(s->a.tick&~1u)?(uint32_t)(s->state.now/1000):0;
    uint32_t lr=0;uc_reg_read(uc,UC_ARM_REG_LR,&lr);
    uc_reg_write(uc,UC_ARM_REG_R0,&value);uc_reg_write(uc,UC_ARM_REG_PC,&lr);
    if(address==(s->a.board&~1u))uc_emu_stop(uc);
}
API Sim *sim_new(uc_engine *uc,const Addresses *a,event_cb event) {
    Sim *s=calloc(1,sizeof(Sim)); if(!s) return NULL;
    s->uc=uc;s->a=*a;s->event=event;s->state.rpm=1000;s->due[0]=s->due[1]=-1;
    if(uc_context_alloc(uc,&s->context)) {free(s);return NULL;}
    const uint32_t addresses[5]={0x40010810u,GB+0x10,GC+0x10,T2,T3};
    for(int i=0;i<5;i++) {
        if(uc_hook_add(uc,&s->hooks[s->hook_count],UC_HOOK_MEM_WRITE,(void*)mmio,s,addresses[i],addresses[i])) goto fail;
        s->hook_count++;
    }
    const uint32_t functions[5]={a->tick,a->delay,a->board,a->status,a->flush};
    for(int i=0;i<5;i++) if(functions[i]) {
        uint32_t address=functions[i]&~1u;
        if(uc_hook_add(uc,&s->hooks[s->hook_count],UC_HOOK_CODE,(void*)simple_hook,s,address,address)) goto fail;
        s->hook_count++;
    }
    return s;
fail:
    for(int i=0;i<s->hook_count;i++)uc_hook_del(uc,s->hooks[i]);
    uc_context_free(s->context);free(s);return NULL;
}
API State *sim_state(Sim *s) {return &s->state;}
API int sim_advance(Sim *s,double ms) {
    double target=s->state.now+ms*1000;
    while(s->state.now<target) {
        uc_err err=cpu(s,2500); if(err) return err;
        uint32_t masked=0;
        for(int n=0;n<100;n++) {uc_reg_read(s->uc,UC_ARM_REG_PRIMASK,&masked);if(!masked)break;err=cpu(s,100);if(err)return err;}
        if(masked) return UC_ERR_RESOURCE;
        double end=fmin(target,s->state.now+1000);
        while(1) {
            int i=s->due[0]>=0 && (s->due[1]<0 || s->due[0]<=s->due[1])?0:1;
            double due=s->due[i]; if(due<0 || due>end) break;
            mechanics(s,fmax(0,due-s->state.now)); s->state.now=fmax(s->state.now,due);
            err=interrupt(s,i);if(err)return err;
        }
        mechanics(s,fmax(0,end-s->state.now));s->state.now=end;
    }
    return 0;
}
API void sim_free(Sim *s) {
    if(!s)return;
    for(int i=0;i<s->hook_count;i++)uc_hook_del(s->uc,s->hooks[i]);
    uc_context_free(s->context);free(s);
}

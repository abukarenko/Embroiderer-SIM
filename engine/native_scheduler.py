"""Optional native scheduler. ARM firmware and its interrupt handlers remain unchanged."""
import ctypes as C
from pathlib import Path
import weakref

class Addresses(C.Structure):
    _fields_ = [(key, C.c_uint32) for key in ('settings','position','motor','between','invert','irq2','irq3','sentinel','tick','delay','board','status','flush')]

class State(C.Structure):
    _fields_ = [('now',C.c_double),('phase',C.c_double),('rpm',C.c_double),
                ('cycles',C.c_uint32),('stitches',C.c_uint32),('trims',C.c_uint32),
                ('down',C.c_int32),('mode',C.c_int32),('trim_on',C.c_int32)]

Event = C.CFUNCTYPE(None,C.c_int,C.c_double,C.c_double)

class NativeScheduler:
    def __init__(self, machine):
        self.uc = machine.uc
        self.dll = C.CDLL(str(Path(__file__).parent / 'native' / 'scheduler.dll'))
        self.dll.sim_new.argtypes = [C.c_void_p,C.POINTER(Addresses),Event]
        self.dll.sim_new.restype = C.c_void_p
        self.dll.sim_state.argtypes = [C.c_void_p];self.dll.sim_state.restype=C.POINTER(State)
        self.dll.sim_advance.argtypes=[C.c_void_p,C.c_double];self.dll.sim_advance.restype=C.c_int
        self.dll.sim_free.argtypes=[C.c_void_p];self.dll.sim_free.restype=None
        owner = weakref.ref(machine)
        def event(kind,x,y):
            m=owner()
            if m is None:return
            if kind==1:
                m.events.append({'type':'trim','x':x,'y':y})
            else:
                m.events.append({'type':'stitch','x':x,'y':y,'x0':m.last_point[0],'y0':m.last_point[1],
                                 'color':m.color,'line':m.pending_stitch_line})
                m.last_point=(x,y)
        self.event = Event(event)
        keys=('settings','sys_position','embroidery_motor_enabled','embroidery_between_stitches','probe_invert_mask','TIM2_IRQHandler','TIM3_IRQHandler')
        simple = ('HAL_GetTick','HAL_Delay','BoardTest_Task','BoardTest_SetGrblStatus','grbl_serial_flush')
        addresses=Addresses(*(machine.symbols[key] for key in keys),machine.SENTINEL,*(machine.symbols.get(key,0) for key in simple))
        self.handle=self.dll.sim_new(machine.uc._uch,C.byref(addresses),self.event)
        if not self.handle:raise RuntimeError('Не удалось создать native scheduler')
        self.state=self.dll.sim_state(self.handle).contents
        self.state.now=machine.now
        self.state.rpm=machine.max_rpm
        self.state.phase=machine.needle_phase
        self.state.down=machine.needle_down
        self.state.cycles=machine.needle_cycles
        self.state.stitches=machine.stitches
        self.state.trims=machine.trim_count
        self.state.trim_on=machine.trim_on

    def advance(self, machine, milliseconds):
        self.state.rpm=machine.max_rpm
        self.state.mode={'auto':0,'up':1,'down':2}[machine.needle_mode]
        self.uc._hook_exception = None
        error=self.dll.sim_advance(self.handle,milliseconds)
        if self.uc._hook_exception is not None:
            raise self.uc._hook_exception
        machine.needle_phase=self.state.phase;machine.needle_down=bool(self.state.down)
        machine.needle_cycles=self.state.cycles;machine.stitches=self.state.stitches
        machine.trim_count=self.state.trims;machine.trim_on=bool(self.state.trim_on)
        machine._feed()
        if error:raise RuntimeError('Native scheduler / Unicorn error: '+str(error))

    def close(self):
        if self.handle:
            self.dll.sim_free(self.handle);self.handle=None

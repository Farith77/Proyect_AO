import { useEffect } from 'react';

// Ejecuta `callback` cada `intervalMs` solo mientras la pestaña está visible.
// Al volver a la pestaña refresca de inmediato. Reduce el Egress de la base de datos.
export function useVisiblePolling(callback, intervalMs, enabled = true) {
  useEffect(() => {
    if (!enabled) return;
    let id = null;
    const start = () => { if (!id) id = setInterval(callback, intervalMs); };
    const stop = () => { clearInterval(id); id = null; };
    const onVisibility = () => {
      if (document.visibilityState === 'visible') { callback(); start(); }
      else stop();
    };
    if (document.visibilityState === 'visible') start();
    document.addEventListener('visibilitychange', onVisibility);
    return () => { stop(); document.removeEventListener('visibilitychange', onVisibility); };
  }, [callback, intervalMs, enabled]);
}

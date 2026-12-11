import { useEffect, useRef } from 'react';

const maxSide = 640;

/** Draws the chosen file on a canvas so no URL string is ever assigned to an element's src. */
export function PhotoPreview({ file }: { file: File }) {
  const canvas = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    let cancelled = false;
    if (typeof createImageBitmap !== 'function') return;
    createImageBitmap(file, { imageOrientation: 'from-image' }).then(bitmap => {
      const target = canvas.current;
      const context = target?.getContext('2d');
      if (cancelled || !target || !context) {
        bitmap.close?.();
        return;
      }
      const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height));
      target.width = Math.max(1, Math.round(bitmap.width * scale));
      target.height = Math.max(1, Math.round(bitmap.height * scale));
      context.drawImage(bitmap, 0, 0, target.width, target.height);
      bitmap.close?.();
    }).catch(() => undefined);
    return () => { cancelled = true; };
  }, [file]);

  return <canvas ref={canvas} className="photo-image" role="img" aria-label="Förhandsvisning av vald bild" />;
}

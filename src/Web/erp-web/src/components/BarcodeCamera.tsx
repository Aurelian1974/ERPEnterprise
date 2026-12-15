import { useEffect, useRef, useState } from 'react';
import type { IScannerControls } from '@zxing/browser';
import { t } from '../i18n';

/**
 * Camera care citește coduri QR și de bare în browser (ZXing, open source; 02.15 M7 decizia 3, comună cu S6). Biblioteca se încarcă doar când
 * camera e pornită. Același cod citit de mai multe ori la rând într-o secundă și jumătate se raportează o singură dată.
 */
export function BarcodeCamera({ onCode }: { readonly onCode: (code: string) => void }) {
  const video = useRef<HTMLVideoElement>(null);
  const handler = useRef(onCode);
  const [error, setError] = useState<string | undefined>();

  useEffect(() => {
    handler.current = onCode;
  }, [onCode]);

  useEffect(() => {
    let controls: IScannerControls | undefined;
    let stopped = false;
    let last = { code: '', at: 0 };
    void (async () => {
      try {
        const { BrowserMultiFormatReader } = await import('@zxing/browser');
        if (stopped || video.current === null) return;
        const reader = new BrowserMultiFormatReader();
        controls = await reader.decodeFromConstraints({ video: { facingMode: 'environment' } }, video.current, (result) => {
          if (result === undefined) return;
          const code = result.getText();
          const now = Date.now();
          if (code === last.code && now - last.at < 1500) return;
          last = { code, at: now };
          handler.current(code);
        });
        if (stopped) controls.stop();
      } catch {
        setError(t('fa.scan.cameraError'));
      }
    })();
    return () => {
      stopped = true;
      controls?.stop();
    };
  }, []);

  return (
    <div className="scan-camera">
      <video ref={video} muted playsInline aria-label={t('fa.scan.camera')} />
      {error !== undefined && (
        <p className="error-text" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}

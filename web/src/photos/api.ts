import { api, mutate } from '../accounts/api';

export interface Photo {
  id: string;
  placeId: string;
  placeName: string | null;
  status: 'pending' | 'processing' | 'approved' | 'rejected' | 'hidden';
  owned: boolean;
  blurhash: string | null;
  width: number | null;
  height: number | null;
  thumbnailUrl: string | null;
  mediumUrl: string | null;
  imageUrl: string | null;
  rejectionReason: string | null;
}

export const photoStatus: Record<Photo['status'], string> = {
  pending: 'Väntar på granskning',
  processing: 'Bearbetas',
  approved: 'Godkänt',
  rejected: 'Avvisat',
  hidden: 'Dolt i väntan på granskning',
};

export const photoTypes = ['image/jpeg', 'image/png', 'image/webp'];
export const defaultMaxBytes = 10 * 1024 * 1024;

function putImage(url: string, file: File, csrf: string | null, signal: AbortSignal, progress: (percent: number) => void) {
  return new Promise<void>((resolve, reject) => {
    signal.throwIfAborted();
    const xhr = new XMLHttpRequest();
    const abort = () => xhr.abort();
    signal.addEventListener('abort', abort, { once: true });
    xhr.addEventListener('loadend', () => signal.removeEventListener('abort', abort));
    xhr.addEventListener('load', () => {
      if (xhr.status >= 200 && xhr.status < 300) resolve();
      else reject(new Error(`Upload returned ${xhr.status}`));
    });
    xhr.addEventListener('error', () => reject(new Error('Upload failed')));
    xhr.addEventListener('abort', () => reject(signal.reason));
    xhr.addEventListener('timeout', () => reject(new Error('Upload timed out')));
    xhr.upload.addEventListener('progress', event => {
      if (event.lengthComputable) progress(Math.round(100 * event.loaded / event.total));
    });
    xhr.open('PUT', url);
    xhr.timeout = 120_000;
    xhr.setRequestHeader('Content-Type', file.type);
    if (csrf) xhr.setRequestHeader('X-XSRF-TOKEN', csrf);
    else xhr.setRequestHeader('If-None-Match', '*');
    xhr.send(file);
  });
}

export async function uploadPhoto(placeId: string, file: File, signal: AbortSignal, progress: (percent: number) => void) {
  const { uploadUrl, key } = await mutate<{ uploadUrl: string; key: string }>('/api/photos/upload-url', 'POST', {
    placeId, contentType: file.type, size: file.size, acceptTerms: true,
  });
  const csrf = uploadUrl.startsWith('/api/photos/uploads/')
    ? (await api<{ token: string }>('/api/auth/csrf', { signal })).token : null;
  await putImage(uploadUrl, file, csrf, signal, progress);
  signal.throwIfAborted();
  await mutate('/api/photos', 'POST', { placeId, key, acceptTerms: true });
}

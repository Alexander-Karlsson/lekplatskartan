import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { api, mutate } from '../accounts/api';
import { type Photo, photoStatus } from './api';
import { PhotoDialog } from './PhotoDialog';

export function MyPhotos({ userId }: { userId: string }) {
  const client = useQueryClient();
  const [selected, setSelected] = useState<Photo>();
  const photos = useQuery({
    queryKey: ['my-photos', userId],
    queryFn: ({ signal }) => api<Photo[]>('/api/me/photos', { signal }),
  });
  const deletion = useMutation({
    mutationFn: (id: string) => mutate(`/api/photos/${id}`, 'DELETE'),
    onSuccess: async () => {
      setSelected(undefined);
      await Promise.all([
        client.invalidateQueries({ queryKey: ['my-photos', userId] }),
        client.invalidateQueries({ queryKey: ['photos'] }),
      ]);
    },
  });

  return <section className="place-photos" aria-label="Mina foton">
    <h2>Mina foton</h2>
    {photos.isError && <p role="alert">Dina foton kunde inte hämtas.</p>}
    {photos.data?.length === 0 && <p>Du har inte lagt till några foton.</p>}
    {photos.data && photos.data.length > 0 && <ul className="photo-status-list">
      {photos.data.map(photo => <li key={photo.id}>
        <div className="photo-heading">
          <div>
            <strong>{photo.placeName}</strong>
            <p>{photoStatus[photo.status]}</p>
          </div>
          <button type="button" className="button button-quiet" aria-label={`Ta bort foto från ${photo.placeName}`}
            onClick={() => { deletion.reset(); setSelected(photo); }}>Ta bort</button>
        </div>
        {photo.rejectionReason && <p className="photo-muted">{photo.rejectionReason}</p>}
      </li>)}
    </ul>}
    {deletion.isSuccess && <p role="status">Fotot har tagits bort.</p>}
    {selected && <PhotoDialog title="Ta bort foto" onClose={() => { if (!deletion.isPending) setSelected(undefined); }}>
      <p>Vill du ta bort fotot från {selected.placeName}?</p>
      {deletion.isError && <p role="alert">Fotot kunde inte tas bort. Försök igen.</p>}
      <button type="button" className="button photo-danger" disabled={deletion.isPending}
        onClick={() => deletion.mutate(selected.id)}>Ta bort foto</button>
    </PhotoDialog>}
  </section>;
}

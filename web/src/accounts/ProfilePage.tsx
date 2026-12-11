import { useMutation } from '@tanstack/react-query';
import { useRef, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useSearchParams } from 'react-router';
import { MyPhotos } from '../photos/MyPhotos';
import { AccountLayout, SignedIn } from './AccountLayout';
import { ApiError, mutate } from './api';
import { useAuth, useProviders, type Account } from './auth';

export function ProfilePage() {
  const { t } = useTranslation();
  return <AccountLayout title={t('account.profile')}>
    <SignedIn>{user => <Profile key={user.id} user={user} />}</SignedIn>
  </AccountLayout>;
}

function Profile({ user }: { user: Account }) {
  const { t } = useTranslation();
  const { setUser } = useAuth();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const dialog = useRef<HTMLDialogElement>(null);
  const providers = useProviders();
  const save = useMutation({
    mutationFn: (displayName: string) => mutate<Account>('/api/me', 'PUT', { displayName }),
    onSuccess: setUser,
  });
  const remove = useMutation({
    mutationFn: (body: { password?: string; confirmation?: string }) => mutate('/api/me', 'DELETE', body),
    onSuccess: async () => {
      dialog.current?.close();
      await setUser(null);
      navigate('/logga-in?deleted=1', { replace: true });
    },
  });
  const link = useMutation({
    mutationFn: () => mutate<Account>('/api/auth/external/google/link', 'POST'),
    onSuccess: async account => {
      await setUser(account);
      setParams({}, { replace: true });
    },
  });

  function deleteAccount(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const value = String(new FormData(event.currentTarget).get('proof'));
    remove.mutate(user.hasPassword ? { password: value } : { confirmation: value });
  }

  return <>
    <p>{user.email}</p>
    <div className="account-roles" aria-label={t('account.roles')}>
      {user.roles.map(role => <span key={role}>{t(`account.roleNames.${role}`)}</span>)}
    </div>
    <form className="account-form" onSubmit={event => {
      event.preventDefault();
      save.mutate(String(new FormData(event.currentTarget).get('displayName')));
    }}>
      <label>{t('account.displayName')}<input name="displayName" autoComplete="nickname" defaultValue={user.displayName} maxLength={80} required /></label>
      <button className="account-button" disabled={save.isPending}>{t('account.save')}</button>
      {save.isSuccess && <p role="status">{t('account.profileSaved')}</p>}
      {save.isError && <p role="alert">{t('account.error')}</p>}
    </form>
    {user.externalLogins.some(login => login.provider === 'Google')
      ? <p role="status">{t('account.googleLinked')}</p>
      : providers.data?.google && user.emailConfirmed && <a href="/api/auth/external/google?link=true">{t('account.googleLink')}</a>}
    {params.get('google') === 'link' && !link.isError && <button className="account-button secondary" type="button" disabled={link.isPending}
      onClick={() => link.mutate()}>{t('account.googleConfirmLink')}</button>}
    {(params.get('google') === 'failed' || link.isError) && <p role="alert">{t('account.googleLinkFailed')}</p>}
    <MyPhotos userId={user.id} />
    <a className="account-button secondary" href="/api/me/export" download>{t('account.export')}</a>
    <button className="account-button danger" type="button" onClick={() => dialog.current?.showModal()}>{t('account.delete')}</button>
    <dialog ref={dialog} className="account-dialog glass glass-strong" aria-labelledby="delete-title" aria-describedby="delete-details"
      onClose={() => {
        dialog.current?.querySelector('form')?.reset();
        remove.reset();
      }} onCancel={event => { if (remove.isPending) event.preventDefault(); }}>
      <h3 id="delete-title">{t('account.delete')}</h3>
      <p id="delete-details">{t('account.deleteDetails')}</p>
      <form className="account-form" onSubmit={deleteAccount}>
        <label>{t(user.hasPassword ? 'account.currentPassword' : 'account.deleteText')}
          <input name="proof" type={user.hasPassword ? 'password' : 'text'}
            autoComplete={user.hasPassword ? 'current-password' : 'off'} maxLength={256}
            pattern={user.hasPassword ? undefined : 'RADERA'} required />
        </label>
        {remove.isError && <p role="alert">{t(remove.error instanceof ApiError && remove.error.status === 429
          ? 'account.limited' : 'account.deleteFailed')}</p>}
        <div className="account-links">
          <button type="button" className="account-button secondary" disabled={remove.isPending}
            onClick={() => dialog.current?.close()}>{t('account.cancel')}</button>
          <button className="account-button danger" disabled={remove.isPending}>{t('account.delete')}</button>
        </div>
      </form>
    </dialog>
  </>;
}

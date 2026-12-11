import { useMutation } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { AccountLayout } from './AccountLayout';
import { ApiError, localReturnUrl, mutate, withReturnUrl } from './api';
import { useAuth, useProviders, type Account } from './auth';

function errorStatus(error: unknown) {
  return error instanceof ApiError ? error.status : 0;
}

function GoogleButton({ returnUrl }: { returnUrl: string }) {
  const { t } = useTranslation();
  const providers = useProviders();
  return <div className="google-section">
    {providers.data?.google
      ? <a className="account-button secondary" href={withReturnUrl('/api/auth/external/google', returnUrl)}>{t('account.google')}</a>
      : <>
        <button className="account-button secondary" type="button" disabled
          aria-describedby={providers.isPending ? undefined : 'google-unavailable'}>{t('account.google')}</button>
        {providers.isSuccess && <p id="google-unavailable">{t('account.googleUnavailable')}</p>}
        {providers.isError && <p id="google-unavailable" role="status">{t('account.error')}</p>}
      </>}
  </div>;
}

export function LoginPage() {
  const { t } = useTranslation();
  const { setUser } = useAuth();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const returnUrl = localReturnUrl(params.get('returnUrl'));
  const [invalid, setInvalid] = useState(false);
  const login = useMutation({
    mutationFn: (body: { email: string; password: string; rememberMe: boolean }) =>
      mutate<Account>('/api/auth/login', 'POST', body),
    onSuccess: async user => {
      await setUser(user);
      navigate(returnUrl, { replace: true });
    },
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    const valid = form.checkValidity();
    setInvalid(!valid);
    login.reset();
    if (valid) login.mutate({ email: String(data.get('email')), password: String(data.get('password')), rememberMe: data.has('remember') });
  }

  const status = errorStatus(login.error);
  const error = status === 401 ? t('account.loginFailed')
    : status === 403 ? t('account.unconfirmed')
      : status === 423 ? t('account.locked')
        : status === 429 ? t('account.limited') : t('account.error');

  return <AccountLayout title={t('account.login')}>
    {params.get('deleted') === '1' && <p role="status">{t('account.deleted')}</p>}
    {params.get('google') === 'failed' && <p role="alert">{t('account.googleFailed')}</p>}
    {params.get('google') === 'existing' && <p role="alert">{t('account.googleExisting')}</p>}
    <form className="account-form" onSubmit={submit} noValidate>
      <EmailField />
      <label>{t('account.password')}<input name="password" type="password" autoComplete="current-password" maxLength={256} required /></label>
      <label className="check"><input name="remember" type="checkbox" />{t('account.remember')}</label>
      {invalid && <p role="alert">{t('account.validation')}</p>}
      {login.isError && <p role="alert">{error}</p>}
      {status === 403 && <Link to="/bekrafta-epost">{t('account.resend')}</Link>}
      <button className="account-button" disabled={login.isPending}>{t('account.login')}</button>
    </form>
    <GoogleButton returnUrl={returnUrl} />
    <div className="account-links">
      <Link to={withReturnUrl('/registrera', returnUrl)}>{t('account.register')}</Link>
      <Link to="/glomt-losenord">{t('account.forgot')}</Link>
    </div>
  </AccountLayout>;
}

type Registration = {
  displayName: string;
  acceptTerms: boolean;
  confirmAdult: boolean;
  email?: string;
  password?: string;
};

export function RegisterPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { setUser } = useAuth();
  const [params] = useSearchParams();
  const google = params.get('google') === '1';
  const returnUrl = localReturnUrl(params.get('returnUrl'));
  const [invalid, setInvalid] = useState<'checks' | 'fields'>();
  const register = useMutation({
    mutationFn: async (body: Registration): Promise<{ user: Account; returnUrl: string } | { email: string }> => google
      ? mutate<{ user: Account; returnUrl: string }>('/api/auth/external/google/complete', 'POST', body)
      : mutate<{ email: string }>('/api/auth/register', 'POST', body),
    onSuccess: async result => {
      if ('user' in result) {
        await setUser(result.user);
        navigate(localReturnUrl(result.returnUrl), { replace: true });
      } else {
        navigate('/bekrafta-epost?status=sent', { replace: true });
      }
    },
  });

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const displayName = String(data.get('displayName')).trim();
    const acceptTerms = data.has('acceptTerms');
    const confirmAdult = data.has('confirmAdult');
    const password = String(data.get('password') ?? '');
    register.reset();
    if (!acceptTerms || !confirmAdult) return setInvalid('checks');
    if (!displayName || !event.currentTarget.checkValidity() || (!google && password.length < 10)) return setInvalid('fields');
    setInvalid(undefined);
    register.mutate({ displayName, acceptTerms, confirmAdult, ...(!google && { email: String(data.get('email')), password }) });
  }

  const status = errorStatus(register.error);
  return <AccountLayout title={t(google ? 'account.googleRegistration' : 'account.register')}>
    <form className="account-form" onSubmit={submit} noValidate>
      <label>{t('account.displayName')}<input name="displayName" autoComplete="nickname" maxLength={80} required /></label>
      {!google && <><EmailField /><NewPasswordField /></>}
      <label className="check"><input name="confirmAdult" type="checkbox" required />{t('account.adult')}</label>
      <label className="check"><input name="acceptTerms" type="checkbox" required />{t('account.termsLabel')}</label>
      <p className="account-links"><Link to="/villkor" target="_blank" rel="noopener">{t('account.terms')}</Link>
        <Link to="/integritet" target="_blank" rel="noopener">{t('account.privacy')}</Link></p>
      {invalid && <p role="alert">{t(invalid === 'checks' ? 'account.requiredChecks' : 'account.validation')}</p>}
      {register.isError && <p role="alert">{t(status === 429 ? 'account.limited' : status === 503 ? 'account.confirmationFailed' : google ? 'account.googleFailed' : 'account.registerFailed')}</p>}
      {google && register.isError && <a href={withReturnUrl('/api/auth/external/google', returnUrl)}>{t('account.google')}</a>}
      <button className="account-button" disabled={register.isPending}>{t('account.register')}</button>
    </form>
    {!google && <GoogleButton returnUrl={returnUrl} />}
    <Link to={withReturnUrl('/logga-in', returnUrl)}>{t('account.login')}</Link>
  </AccountLayout>;
}

function EmailField() {
  const { t } = useTranslation();
  return <label>{t('account.email')}<input name="email" type="email" autoComplete="email" maxLength={256} required /></label>;
}

function NewPasswordField() {
  const { t } = useTranslation();
  return <div className="account-password-field">
    <label>{t('account.newPassword')}<input name="password" type="password" autoComplete="new-password" minLength={10}
      maxLength={256} aria-describedby="password-hint" required /></label>
    <small id="password-hint">{t('account.passwordHint')}</small>
  </div>;
}

function EmailForm({ reset = false }: { reset?: boolean }) {
  const { t } = useTranslation();
  const request = useMutation({
    mutationFn: (email: string) => mutate(reset ? '/api/auth/forgot-password' : '/api/auth/resend-confirmation', 'POST', { email }),
  });
  return <form className="account-form" onSubmit={event => {
    event.preventDefault();
    request.mutate(String(new FormData(event.currentTarget).get('email')));
  }}>
    <EmailField />
    <button className="account-button" disabled={request.isPending}>{t(reset ? 'account.sendReset' : 'account.resend')}</button>
    {request.isSuccess && <p role="status">{t(reset ? 'account.resetSent' : 'account.confirmationSent')}</p>}
    {request.isError && <p role="alert">{t(errorStatus(request.error) === 429 ? 'account.limited' : 'account.error')}</p>}
  </form>;
}

export function ConfirmPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const status = params.get('status');
  return <AccountLayout title={t('account.confirmation')}>
    {status === 'confirmed' && <p role="status">{t('account.confirmed')}</p>}
    {status === 'sent' && <p role="status">{t('account.checkMail')}</p>}
    {status === 'invalid' && <p role="alert">{t('account.confirmationInvalid')}</p>}
    {status !== 'confirmed' && <EmailForm />}
    <Link to="/logga-in">{t('account.login')}</Link>
  </AccountLayout>;
}

export function ForgotPage() {
  const { t } = useTranslation();
  return <AccountLayout title={t('account.forgotTitle')}>
    <EmailForm reset />
    <Link to="/logga-in">{t('account.login')}</Link>
  </AccountLayout>;
}

export function ResetPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const userId = params.get('userId');
  const code = params.get('code');
  const request = useMutation({
    mutationFn: (password: string) => mutate('/api/auth/reset-password', 'POST', { userId, code, password }),
  });
  return <AccountLayout title={t('account.reset')}>
    {request.isSuccess ? <p role="status">{t('account.resetDone')}</p> : userId && code
      ? <form className="account-form" onSubmit={event => {
        event.preventDefault();
        request.mutate(String(new FormData(event.currentTarget).get('password')));
      }}>
        <NewPasswordField />
        <button className="account-button" disabled={request.isPending}>{t('account.reset')}</button>
        {request.isError && <p role="alert">{t(errorStatus(request.error) === 429 ? 'account.limited' : 'account.resetInvalid')}</p>}
      </form>
      : <p role="alert">{t('account.resetInvalid')}</p>}
    <Link to="/logga-in">{t('account.login')}</Link>
  </AccountLayout>;
}

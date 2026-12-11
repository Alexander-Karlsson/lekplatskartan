import { useTranslation } from 'react-i18next';
import { AccountLayout } from './AccountLayout';

export function PrivacyPage() {
  const { t } = useTranslation();
  return <AccountLayout title={t('account.privacy')}>
    <article className="account-policy">
      <strong>{t('account.draft')}</strong>
      <h3>Uppgifter som vi behandlar</h3>
      <p>För ditt konto sparar vi e-postadress, visningsnamn, roller, favoriter och tidpunkter för registrering,
        godkända villkor och åldersbekräftelse. Vi sparar även om e-postadressen är bekräftad.
        Om du väljer lösenord lagrar vi en lösenordshash. Om du kopplar Google sparar vi leverantörens konto-ID.</p>
      <h3>Ändamål och rättslig grund</h3>
      <p>Vi använder uppgifterna för att tillhandahålla kontot, inloggningen och favoriterna enligt villkoren (avtal).
        Vi använder sessions- och säkerhetscookies för inloggning och för att skydda kontot. IP-adressen används för
        att begränsa täta anrop. Den föreslagna rättsliga grunden för säkerhetsbehandlingen är berättigat intresse.</p>
      <h3>Lagring och mottagare</h3>
      <p>Kontouppgifter sparas medan kontot finns. När du raderar kontot tas uppgifterna bort ur den aktiva databasen.
        Lagringstider för säkerhetsloggar och säkerhetskopior ska fastställas före lansering.</p>
      <p>Fotons original ligger tillfälligt i karantän och raderas efter bearbetning, normalt inom ett dygn.
        Bildfiler som visas i tjänsten har kodats om utan metadata som GPS-koordinater.
        Fotona tas bort när du tar bort dem i profilen eller raderar kontot. Kontoexporten innehåller metadata om dina foton.</p>
      <p>Planerade leverantörer är Fly.io för drift, Cloudflare för nätverkstjänster och en e-postleverantör.
        Personuppgiftsbiträden, lagringsplatser och eventuella överföringar ska bekräftas före lansering.
        Om du väljer Google-inloggning behandlar Google uppgifter för att verifiera ditt Google-konto.</p>
      <h3>Dina rättigheter och kontakt</h3>
      <p>I profilen kan du ladda ner dina kontouppgifter i JSON, ändra visningsnamn och radera kontot.
        Du kan också begära tillgång, rättelse, radering, begränsning och dataportabilitet när reglerna ger rätt till det,
        invända mot behandling och klaga hos Integritetsskyddsmyndigheten.</p>
      <p>Personuppgiftsansvarig och kontaktadress fylls i före lansering.</p>
    </article>
  </AccountLayout>;
}

export function TermsPage() {
  const { t } = useTranslation();
  return <AccountLayout title={t('account.terms')}>
    <article className="account-policy">
      <strong>{t('account.draft')}</strong>
      <h3>Konto och åldersgräns</h3>
      <p>Du måste ha fyllt 18 år för att skapa ett konto. Du ansvarar för att skydda dina inloggningsuppgifter.
        Du kan radera kontot i din profil.</p>
      <h3>Kartuppgifter</h3>
      <p>Uppgifter om lekplatser kan ändras. Kontrollera öppettider, tillträde och utrustning på plats eller hos den ansvariga.</p>
      <h3>Foton</h3>
      <p>Ladda bara upp egna foton på platsen och utrustningen. Barn och vuxna får inte kunna identifieras i bilden.
        Du behåller upphovsrätten och ger Lekplatskartan en icke-exklusiv licens att visa fotot i tjänsten.
        Du kan rapportera olämpliga foton i galleriet och ta bort dina egna foton i profilen.</p>
    </article>
  </AccountLayout>;
}

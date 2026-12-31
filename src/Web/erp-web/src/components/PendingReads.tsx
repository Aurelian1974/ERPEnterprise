import { t } from '../i18n';
import { LoadError } from './LoadError';

interface PendingRead {
  readonly isLoadingError: boolean;
  readonly error: Error | null;
  readonly refetch: () => unknown;
}

/** Locul unor date încă necitite: „Se încarcă…” sau eroarea citirilor căzute, câte una pe cauză, cu reîncercarea lor (R241). */
export function PendingReads({ reads }: { readonly reads: readonly PendingRead[] }) {
  const failed = reads.filter((read) => read.isLoadingError);
  const causes = [...new Set(failed.map((read) => read.error?.message))];
  if (causes.length === 0) {
    return (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }
  return causes.map((cause) => (
    <LoadError
      key={cause}
      message={cause}
      onRetry={() => {
        for (const read of failed.filter((one) => one.error?.message === cause)) {
          void read.refetch();
        }
      }}
    />
  ));
}

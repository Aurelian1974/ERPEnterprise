import { useEffect, useRef, useState } from 'react';
import { Bell } from 'lucide-react';
import { useNavigate } from 'react-router';
import { t } from '../i18n';
import { formatDate } from '../format/date';
import { useMarkNotificationsRead, useNotifications, type NotificationItem } from './notificationsApi';

const timeFormat = new Intl.DateTimeFormat('ro-RO', { timeZone: 'Europe/Bucharest', hour: '2-digit', minute: '2-digit' });

/** „14:05” pentru azi, altfel „zz.ll.aaaa” (UI-04). */
export function notificationTime(createdAt: string, now: Date = new Date()): string {
  const date = new Date(createdAt);
  return formatDate(date) === formatDate(now) ? timeFormat.format(date) : formatDate(date);
}

/** Clopotelul din antet (02.01, 4.7): insigna cu cele necitite si lista ultimelor notificari; o notificare cu legatura deschide ecranul ei. */
export function NotificationBell({ enabled }: { readonly enabled: boolean }) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const navigate = useNavigate();
  const { data } = useNotifications(enabled);
  const mark = useMarkNotificationsRead();
  const unread = data?.unread ?? 0;
  const items = data?.items ?? [];

  useEffect(() => {
    if (!open) {
      return undefined;
    }
    const onPointer = (event: MouseEvent) => {
      if (root.current !== null && !root.current.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpen(false);
      }
    };
    document.addEventListener('mousedown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const openItem = (item: NotificationItem) => {
    if (item.readAt === null || item.readAt === undefined) {
      mark.mutate(item.id);
    }
    if (item.link !== null && item.link !== undefined && item.link.startsWith('/')) {
      setOpen(false);
      void navigate(item.link);
    }
  };

  const label = unread > 0 ? t('notifications.unread', { count: unread }) : t('header.notifications');
  return (
    <div className="notif" ref={root}>
      <button
        type="button"
        className="icon-btn notif-btn"
        aria-label={label}
        title={label}
        aria-haspopup="dialog"
        aria-expanded={open}
        disabled={!enabled}
        onClick={() => setOpen((value) => !value)}
      >
        <Bell size={18} strokeWidth={1.75} aria-hidden="true" />
        {unread > 0 && (
          <span className="notif-badge" aria-hidden="true">
            {unread > 99 ? '99+' : unread}
          </span>
        )}
      </button>
      {open && (
        <div className="notif-panel" role="dialog" aria-label={t('header.notifications')}>
          <div className="notif-head">
            <strong>{t('header.notifications')}</strong>
            <button type="button" className="notif-mark" disabled={unread === 0 || mark.isPending} onClick={() => mark.mutate(null)}>
              {t('notifications.markAll')}
            </button>
          </div>
          {items.length === 0 ? (
            <p className="notif-empty">{t('notifications.empty')}</p>
          ) : (
            <ul className="notif-list">
              {items.map((item) => (
                <li key={item.id}>
                  <button type="button" className={item.readAt ? 'notif-item' : 'notif-item notif-unread'} onClick={() => openItem(item)}>
                    <span className="notif-title">{item.title}</span>
                    {item.body ? <span className="notif-body">{item.body}</span> : null}
                    <span className="notif-time">{notificationTime(item.createdAt)}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  );
}

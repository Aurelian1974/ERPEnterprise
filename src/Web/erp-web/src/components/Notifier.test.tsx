import { act, render, screen } from '@testing-library/react';
import { useImperativeHandle, type Ref } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider, useNotifier } from './Notifier';

// Toast-ul Syncfusion manipuleaza DOM-ul direct (animatii); in jsdom se verifica regiunea role="status" si ce primeste el.
const show = vi.hoisted(() => vi.fn<(options: { content: unknown }) => void>());
vi.mock('@syncfusion/ej2-react-notifications', () => ({
  ToastComponent: ({ ref }: { readonly ref: Ref<unknown> }) => {
    useImperativeHandle(ref, () => ({ show }));
    return null;
  },
}));
beforeEach(() => show.mockClear());

function SaveButton({ message = 'Modificările au fost salvate.' }: { readonly message?: string }) {
  const { notify } = useNotifier();
  return (
    <button type="button" onClick={() => notify(message)}>
      Salvează
    </button>
  );
}

describe('notificări', () => {
  it('confirmarea salvării e anunțată și cititoarelor de ecran', () => {
    render(
      <NotifierProvider>
        <SaveButton />
      </NotifierProvider>,
    );

    act(() => screen.getByRole('button', { name: 'Salvează' }).click());

    expect(screen.getByRole('status')).toHaveTextContent('Modificările au fost salvate.');
  });

  // Un sir ar fi luat de Syncfusion drept selector sau sablon („button”, „De trimis”), apoi drept HTML (R229).
  it.each(['button', 'De trimis', 'Clientul <b>Alfa</b> ${1 + 1}'])('textul „%s” ajunge în notificare ca text, nu ca selector, șablon sau HTML', (message) => {
    render(
      <NotifierProvider>
        <SaveButton message={message} />
      </NotifierProvider>,
    );

    act(() => screen.getByRole('button', { name: 'Salvează' }).click());

    const content = show.mock.calls[0]?.[0].content as HTMLElement;
    expect(content).toBeInstanceOf(HTMLElement);
    expect(content.textContent).toBe(message);
    expect(content.childElementCount).toBe(0);
  });
});

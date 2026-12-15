import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { ExportButtons } from './ExportButtons';

describe('exportul rapoartelor', () => {
  it('cere formatul ales: Excel, CSV sau PDF', async () => {
    const onExport = vi.fn();
    render(<ExportButtons busy={false} onExport={onExport} />);
    await userEvent.click(screen.getByRole('button', { name: 'PDF' }));
    await userEvent.click(screen.getByRole('button', { name: 'CSV' }));
    await userEvent.click(screen.getByRole('button', { name: 'Excel' }));
    expect(onExport.mock.calls.map((c) => c[0] as unknown)).toEqual(['Pdf', 'Csv', 'Excel']);
  });

  it('nu exportă cât timp o operație e în curs', () => {
    render(<ExportButtons busy onExport={vi.fn()} />);
    for (const button of screen.getAllByRole('button')) expect(button).toBeDisabled();
  });
});

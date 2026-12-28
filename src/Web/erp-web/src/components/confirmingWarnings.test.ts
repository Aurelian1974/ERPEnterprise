import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { confirmingWarnings } from './confirmingWarnings';

const refusal = (code?: string, detail = 'Motivul serverului.') => new ApiError(409, { detail, code });
const questions = { A: 'Confirmați A?', B: 'Confirmați B?' };
const confirm = vi.fn<(message?: string) => boolean>();

/** O scriere oprita, pe rand, de fiecare avertizare neconfirmata; tine minte ce i s-a trimis. */
const guarded = (...codes: string[]) => {
  const sent: string[][] = [];
  const write = (confirmed: ReadonlySet<string>) => {
    sent.push([...confirmed]);
    const code = codes.find((c) => !confirmed.has(c));
    return code === undefined ? Promise.resolve('salvat') : Promise.reject(refusal(code, `Oprit de ${code}.`));
  };
  return { sent, write };
};

describe('confirmingWarnings', () => {
  beforeEach(() => {
    confirm.mockReset().mockReturnValue(true);
    vi.stubGlobal('confirm', confirm);
  });
  afterEach(() => vi.unstubAllGlobals());

  it('fără avertizări trimite o singură dată și nu întreabă', async () => {
    const { sent, write } = guarded();
    await expect(confirmingWarnings(questions, write)).resolves.toBe('salvat');
    expect(sent).toEqual([[]]);
    expect(confirm).not.toHaveBeenCalled();
  });

  it('întreabă la fiecare avertizare, cu mesajul serverului, și retrimite cu tot ce s-a confirmat', async () => {
    const { sent, write } = guarded('A', 'B');
    await expect(confirmingWarnings(questions, write)).resolves.toBe('salvat');
    expect(sent).toEqual([[], ['A'], ['A', 'B']]);
    expect(confirm.mock.calls).toEqual([['Oprit de A.\n\nConfirmați A?'], ['Oprit de B.\n\nConfirmați B?']]);
  });

  it('avertizarea respinsă rămâne refuzul scrierii', async () => {
    confirm.mockReturnValue(false);
    const { sent, write } = guarded('A');
    await expect(confirmingWarnings(questions, write)).rejects.toThrow('Oprit de A.');
    expect(sent).toEqual([[]]);
  });

  it('aceeași avertizare, refuzată și după confirmare, nu se mai întreabă', async () => {
    const write = vi.fn(() => Promise.reject(refusal('A')));
    await expect(confirmingWarnings(questions, write)).rejects.toThrow('Motivul serverului.');
    expect(write).toHaveBeenCalledTimes(2);
    expect(confirm).toHaveBeenCalledTimes(1);
  });

  it.each([
    ['un refuz cu alt cod', refusal('C')],
    ['un refuz fără cod', refusal()],
    ['rețeaua căzută', new Error('Fără rețea')],
  ])('%s nu se poate confirma', async (_name, error) => {
    const write = vi.fn(() => Promise.reject(error));
    await expect(confirmingWarnings(questions, write)).rejects.toBe(error);
    expect(write).toHaveBeenCalledTimes(1);
    expect(confirm).not.toHaveBeenCalled();
  });
});

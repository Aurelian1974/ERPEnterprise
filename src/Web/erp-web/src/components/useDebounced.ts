import { useEffect, useState } from 'react';

/** Textul cautat ajunge la server dupa o scurta pauza, nu la fiecare tasta. */
export function useDebounced(value: string, delay = 250): string {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return debounced;
}

import { StrictMode } from 'react';
import './i18n/zodMessages';
import { createRoot } from 'react-dom/client';
import { Telemetry } from '@syncfusion/ej2-base';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider } from 'react-router';
import { retryQuery } from './api/problem';
import { createRouter } from './app/routes';
import { NotifierProvider } from './components/Notifier';
// Paleta (ST5) inaintea temei Syncfusion; theme/syncfusion.css vine dupa ea si ii rescrie variabilele.
import './theme/tokens.css';
import './theme/font.css';
import '@syncfusion/ej2-tailwind3-theme/styles/base/base.css';
import '@syncfusion/ej2-tailwind3-theme/styles/button/button.css';
import '@syncfusion/ej2-tailwind3-theme/styles/input/input.css';
import '@syncfusion/ej2-tailwind3-theme/styles/popup/popup.css';
import '@syncfusion/ej2-tailwind3-theme/styles/list-view/list-view.css';
import '@syncfusion/ej2-tailwind3-theme/styles/drop-down-base/drop-down-base.css';
import '@syncfusion/ej2-tailwind3-theme/styles/drop-down-list/drop-down-list.css';
import '@syncfusion/ej2-tailwind3-theme/styles/multi-select/multi-select.css';
import '@syncfusion/ej2-tailwind3-theme/styles/drop-down-button/drop-down-button.css';
import '@syncfusion/ej2-tailwind3-theme/styles/textbox/textbox.css';
import '@syncfusion/ej2-tailwind3-theme/styles/numerictextbox/numerictextbox.css';
import '@syncfusion/ej2-tailwind3-theme/styles/calendar/calendar.css';
import '@syncfusion/ej2-tailwind3-theme/styles/datepicker/datepicker.css';
import '@syncfusion/ej2-tailwind3-theme/styles/switch/switch.css';
import '@syncfusion/ej2-tailwind3-theme/styles/check-box/check-box.css';
import '@syncfusion/ej2-tailwind3-theme/styles/treeview/treeview.css';
import '@syncfusion/ej2-tailwind3-theme/styles/grid/grid.css';
import '@syncfusion/ej2-tailwind3-theme/styles/pager/pager.css';
import '@syncfusion/ej2-tailwind3-theme/styles/toast/toast.css';
import './theme/syncfusion.css';
import './styles.css';

// Syncfusion trimite la Azure ce componente se folosesc, cand aplicatia e deschisa pe localhost sau pe un nume cu „dev” (deci si chiar pe serverul
// clientului). Aplicatia nu cere nimic din afara serverului ei (R229): politica de continut ar opri cererea, aici nici nu mai porneste.
Telemetry.disable();

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      refetchOnWindowFocus: false,
      retry: retryQuery,
      // Citirea fără rețea eșuează și se spune (R241); altfel ar aștepta tăcută conexiunea, cu listele goale. La revenirea rețelei se reia singură.
      networkMode: 'always',
      refetchOnReconnect: true,
    },
  },
});

const root = document.getElementById('root');
if (root === null) {
  throw new Error('Elementul #root lipsește din index.html.');
}

createRoot(root).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <NotifierProvider>
        <RouterProvider router={createRouter()} />
      </NotifierProvider>
    </QueryClientProvider>
  </StrictMode>,
);

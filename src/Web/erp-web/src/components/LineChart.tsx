import { memo, useMemo } from 'react';
import {
  ChartComponent,
  DateTime,
  Inject,
  Legend,
  LineSeries,
  SeriesCollectionDirective,
  SeriesDirective,
  Tooltip,
  type AxisModel,
  type LegendSettingsModel,
  type TooltipSettingsModel,
} from '@syncfusion/ej2-react-charts';
import { loadRomanianCulture } from './DateInput';

// Graficul liniar comun (ST4: Chart Syncfusion printr-o componenta proprie): axa X pe date (lunile in romana), axa Y numerica cu virgula zecimala,
// legenda si tooltip. Seriile vin memorate de apelant; axele si setarile sunt stabile (UI-12), deci graficul nu se reconstruieste la fiecare randare.

export interface ChartPoint {
  readonly x: Date;
  readonly y: number;
}

export interface LineChartSeries {
  readonly key: string;
  readonly name: string;
  readonly points: readonly ChartPoint[];
  readonly dashed?: boolean;
}

const LEGEND: LegendSettingsModel = { visible: true, position: 'Bottom' };
const TOOLTIP: TooltipSettingsModel = { enable: true, header: '${series.name}', format: '${point.x}: <b>${point.y}</b>' };
const MARKER = { visible: true, width: 7, height: 7 };

export const LineChart = memo(function LineChart({
  series,
  yTitle,
  label,
  height = '280px',
}: {
  readonly series: readonly LineChartSeries[];
  readonly yTitle: string;
  readonly label: string;
  readonly height?: string;
}) {
  loadRomanianCulture();
  const xAxis = useMemo<AxisModel>(
    () => ({ valueType: 'DateTime', labelFormat: 'MMM yyyy', intervalType: 'Months', edgeLabelPlacement: 'Shift', majorGridLines: { width: 0 } }),
    [],
  );
  const yAxis = useMemo<AxisModel>(() => ({ title: yTitle, labelFormat: 'n2', rangePadding: 'Round' }), [yTitle]);
  return (
    <div role="img" aria-label={label}>
      <ChartComponent locale="ro" theme="Tailwind3" height={height} primaryXAxis={xAxis} primaryYAxis={yAxis} legendSettings={LEGEND} tooltip={TOOLTIP}>
        <Inject services={[LineSeries, DateTime, Legend, Tooltip]} />
        <SeriesCollectionDirective>
          {series.map((s) => (
            <SeriesDirective
              key={s.key}
              type="Line"
              name={s.name}
              dataSource={s.points as ChartPoint[]}
              xName="x"
              yName="y"
              marker={MARKER}
              width={2}
              dashArray={s.dashed === true ? '6,4' : ''}
            />
          ))}
        </SeriesCollectionDirective>
      </ChartComponent>
    </div>
  );
});

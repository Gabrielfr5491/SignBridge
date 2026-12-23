import { ChangeDetectionStrategy, Component } from '@angular/core';

const CREATIVE_COMMONS = 'https://creativecommons.org/licenses';

/** Whose recordings and sentences taught the site to read Libras. Their licences ask for this credit. */
const LICENCES = [
  {
    name: 'CC BY-NC-SA 4.0',
    url: `${CREATIVE_COMMONS}/by-nc-sa/4.0/deed.pt-br`,
    sources: [
      {
        name: 'Libras Signbank',
        authors: 'Quadros, versão 2.0, 2023, UFSC',
        url: 'https://signbank.libras.ufsc.br',
      },
      {
        name: 'LSFB',
        authors: 'Fink et al., 2021, Universidade de Namur',
        url: 'https://lsfb.info.unamur.be',
      },
    ],
  },
  {
    name: 'CC BY-NC 4.0',
    url: `${CREATIVE_COMMONS}/by-nc/4.0/deed.pt-br`,
    sources: [
      {
        name: 'LIBRAS-EQT-UECE',
        authors: 'Moraes et al., 2026',
        url: 'https://doi.org/10.5281/zenodo.21398895',
      },
      {
        name: 'BIM-SIGN',
        authors: 'Japar e Abdul Raki, 2026',
        url: 'https://doi.org/10.5281/zenodo.21631884',
      },
    ],
  },
  {
    name: 'CC BY 4.0',
    url: `${CREATIVE_COMMONS}/by/4.0/deed.pt-br`,
    sources: [
      {
        name: 'MINDS-Libras',
        authors: 'Almeida et al., 2019',
        url: 'https://doi.org/10.5281/zenodo.2667329',
      },
      {
        name: 'Synae',
        authors: 'Pereira Sousa et al., 2026',
        url: 'https://doi.org/10.5281/zenodo.20724652',
      },
      {
        name: 'SignEdu-LIBRAS',
        authors: 'Silva et al., 2026',
        url: 'https://doi.org/10.5281/zenodo.24954075',
      },
      {
        name: 'SWL-LSE',
        authors: 'Alba-Castro et al., 2024, Universidade de Vigo',
        url: 'https://doi.org/10.5281/zenodo.13691887',
      },
      {
        name: 'LSE-FS-UVigo',
        authors: 'Ruanova Lea et al., 2025, Universidade de Vigo',
        url: 'https://doi.org/10.5281/zenodo.15797079',
      },
      {
        name: 'USL',
        authors: 'Jabeen et al., 2026',
        url: 'https://doi.org/10.5281/zenodo.24916763',
      },
    ],
  },
  {
    name: 'MIT',
    url: 'https://opensource.org/license/mit',
    sources: [
      {
        name: 'ASLNow!',
        authors: 'sid220, 2023',
        url: 'https://huggingface.co/datasets/sid220/asl-now-fingerspelling',
      },
    ],
  },
  {
    name: 'CC BY-SA 4.0',
    url: `${CREATIVE_COMMONS}/by-sa/4.0/deed.pt-br`,
    sources: [
      {
        name: 'VLibrasBD',
        authors: 'Lima et al., 2025, LAViD-UFPB',
        url: 'https://doi.org/10.17632/ryj88ckjww.2',
      },
    ],
  },
] as const;

@Component({
  selector: 'sb-reading-credits',
  standalone: true,
  template: `
    @for (licence of licences; track licence.name; let end = $last) {
      @for (source of licence.sources; track source.url; let last = $last) {
        <a [href]="source.url" target="_blank" rel="noopener">{{ source.name }}</a>
        ({{ source.authors }}){{ last ? ', licença ' : ', ' }}
      }
      <a [href]="licence.url" target="_blank" rel="noopener">{{ licence.name }}</a>{{
        end ? '.' : '; '
      }}
    }
  `,
  styles: 'a { text-underline-offset: 0.2em; }',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReadingCreditsComponent {
  readonly licences = LICENCES;
}

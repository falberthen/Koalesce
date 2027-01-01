# Cases

Public API specifications, copied without changes. `CaseTests` merges each one and compares every field with the result.
Each one is merged to its own OpenAPI version, and specifications older than 3.1 also to 3.1. Swagger 2.0 specifications are merged to 3.0 and 3.1.
To add a case, name the file `{api}.openapi-{version}.{json|yaml}` and add it to the table.

| File | Origin | Copyright |
|---|---|---|
| `adyen-management.openapi-3.1.0.yaml` | [Adyen/adyen-openapi](https://github.com/Adyen/adyen-openapi/blob/main/yaml/ManagementService-v3.yaml) | Copyright (c) 2017 Adyen bv |
| `deutschebahn-fasta.openapi-2.0.json` | [APIs.guru](https://api.apis.guru/v2/specs/deutschebahn.com/fasta/2.1/swagger.json) | Deutsche Bahn, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| `github.openapi-3.1.0.yaml` | [github/rest-api-description](https://github.com/github/rest-api-description/blob/main/descriptions-next/api.github.com/api.github.com.yaml) | Copyright (c) 2020 GitHub |
| `github-enterprise.openapi-3.0.3.json` | [github/rest-api-description](https://github.com/github/rest-api-description/blob/main/descriptions/ghes-3.14/ghes-3.14.json) | Copyright (c) 2020 GitHub |
| `openai.openapi-3.1.0.yaml` | [openai/openai-openapi](https://github.com/openai/openai-openapi/blob/master/openapi.yaml) | Copyright (c) OpenAI (https://openai.com) |
| `stripe.openapi-3.0.0.json` | [stripe/openapi](https://github.com/stripe/openapi/blob/master/openapi/spec3.json) | Copyright (c) 2011- Stripe, Inc. (https://stripe.com) |
| `vestorly.openapi-2.0.json` | [APIs.guru](https://api.apis.guru/v2/specs/vestorly.com/1.0.0/swagger.json) | Copyright (c) Vestorly |

All of them, except `deutschebahn-fasta`, use the MIT License:

> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

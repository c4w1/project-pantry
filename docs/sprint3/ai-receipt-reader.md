# AI Receipt Reader

An opt-in receipt reader that sends the photo to Claude Haiku 5.5 instead of using Tesseract. It is off by default, because OCR is MJ's lane, and Tesseract stays the fallback.

## Turning it on

Settings has a toggle, "Read receipts with AI (uses your API key)", saved in `UserSettings` as `Receipts.ReadWithAi` when the user presses Save Settings. Only the saved value `true` turns it on, so a missing or damaged value never sends a photo anywhere.

The reader always uses the saved Anthropic key, through `IAiProviderConfigLoader`, whichever provider is selected for recipes. The key stays in Windows Credential Locker and is read for each scan.

`AiReceiptOcrProcessor` is the registered `IReceiptOcrProcessor`. With the toggle off it passes the photo straight to Tesseract and nothing else happens.

## When it falls back

Everything below still gives the user a scan to review, read by Tesseract, with a warning bar saying why. The bar's text ends "This receipt was read on this PC instead."

| What happened | The bar starts |
| --- | --- |
| No key saved | Add your Anthropic API key in Settings to read receipts with AI. |
| The saved key has the wrong format | Your saved Anthropic API key doesn't look right. Update it in Settings. |
| 401 or 403 | Anthropic rejected your API key. Check it in Settings. |
| 429 | Anthropic is limiting requests right now. |
| 5xx, no connection or a timeout | Couldn't reach Anthropic. |
| Any other 4xx | Anthropic couldn't handle the request. |
| `stop_reason: "refusal"` | Anthropic declined to read this image. |
| `stop_reason: "max_tokens"`, a reply that isn't the expected JSON, or one with no lines | The AI reader sent back a reply that couldn't be read. |
| Still too large, or a format the model doesn't take | This photo couldn't be sent to the AI reader. |
| Anything unexpected | The AI reader ran into a problem. |

Cancelling is not a failure, so it stops the scan without falling back. A photo the preparer can't decode, such as WebP on a PC without the optional extension, is sent as it is. The temporary copies are always deleted.

The log gets the receipt ID, status codes, failure kinds, exception types and line counts. It never gets the image, the key, the reply or an exception's message, which can quote any of them.

## How a reading reaches the review pages

The smallest contract change that keeps one pipeline: the reader's lines become ordinary INT-01 lines, each carrying what the reader understood it to be. The fields are in `docs/sprint2-integration-contracts.md`.

| Step | With a reading | Without one |
| --- | --- | --- |
| Upload review | Lines show "Read by AI" and aren't highlighted. | Lines show their confidence and low ones are highlighted. |
| Is it an item? | The reading says. | The extractor and filter say. |
| Which ingredient? | Learned alias, then the reading's name, then the classifier if it had no name. | Learned alias, then the classifier. |
| Quantity and unit | The reading's, then what the parser finds in the text. | What the parser finds in the text. |
| Classification review | Named lines start classified and included, and show "Read by AI". | The match percentage, with low ones to confirm. |

- **Editing takes a line back to the rules.** A reading applies only while every line it read is there, unedited and in order. So correcting a misread line, or removing a quantity line, sends that item through the same rules as a Tesseract line.
- **The rules still see the whole receipt.** Their header and footer rules depend on a line's position, so an edited store name is still recognised as a header.
- **An accepted AI name isn't learned.** Nobody decided anything, and the reader will name the line again next time. A rename is learned, and beats the reader from then on.
- **Names are title-cased on the way in.** The model is asked for lowercase names, as the brief says, but pantry names are title case, and "whole milk" and "Whole Milk" would otherwise look like two spellings.

## How it's tested

`AnthropicReceiptReaderTests`, `AnthropicReceiptReaderReplyTests` and `AiReceiptReaderEndToEndTests` run the real reader on `FakeHttpMessageHandler`. The end-to-end tests go from the photo to the pantry over a real database, with only the network, the key store, the Windows image decoders and Tesseract replaced.

The replies in `tests/ProjectPantry.Tests/Fixtures/Receipts/AiReplies` are based on the receipt text fixtures, but **they were written by hand in the documented shape, not captured from the API**, because no real key may be used on this branch. They show what the app does with a reply of that shape. They can't show how well Haiku 5.5 reads a receipt, or how closely it follows the naming rules. Replace them with real replies once someone has run the reader with a key.

## Limits

- **The price check only says something is wrong.** It can't say which line, and it can't run on a receipt with no subtotal line. The warning stays on the upload page until the next scan.
- **Prices go no further than the check.** `ReceiptIngredientEntry` has no price field, so they don't reach the review pages or purchase history.
- **A JPEG can be re-encoded twice.** The stored copy is prepared for Tesseract first (3,000 px) and then for the model.
- **A slow reply counts as an outage.** The client gives up after 90 seconds, and the user sees "Couldn't reach Anthropic."

## What the docs say

Read on 2026-11-09 from `platform.claude.com/docs/en`: `build-with-claude/vision`, `models/haiku-5-5/overview`, `models/haiku-5-5/migration-guide`, `build-with-claude/structured-outputs` and `build-with-claude/effort`.

| Question | The docs | What the reader does |
| --- | --- | --- |
| Model | `claude-haiku-5-5`: "a fixed model ID with no date suffix and no separate alias". Takes text and images. | Sends that ID. It doesn't use the recipe model chosen in Settings. |
| Image formats | JPEG, PNG, GIF and WebP. | Sends JPEG, PNG or WebP, which are all an upload can become. |
| Largest image | Haiku 5.5 is in the high-resolution tier: 2,576 px on the long edge and 4,784 visual tokens, where an image costs `⌈width / 28⌉ × ⌈height / 28⌉`. Larger images are downscaled by the API. | Downscales to both limits first, so nothing is uploaded only to be shrunk. |
| Largest upload | 10 MB per image, base64-encoded, on the Claude API. 8000 × 8000 px is the hard limit on dimensions. | Rewrites an oversized image as JPEG. Refuses anything still over 7.5 MB, which is 10 MB once encoded, without calling the API. |
| Image metadata | "Claude does not parse or receive any metadata from images". | Applies EXIF rotation by rewriting the image, because a sideways phone photo would otherwise arrive sideways. |
| Image placement | Claude "works best when images come before text". | Puts the image block first. |
| Structured outputs | `claude-haiku-5-5` is listed. The schema goes in `output_config.format` with `type: "json_schema"`, and the reply is a normal `text` block. | Reads the reply from the `text` block, selecting blocks by type because a thinking block can come first. |
| Schema rules | Every object needs `additionalProperties: false`. No `minimum`, `maximum`, `minLength` or `maxLength`. At most 24 optional parameters and 16 union-typed parameters across a request. | Every property is required, nullable ones allow `null`, and there are four unions. |
| Sampling parameters | "Omit `temperature`, `top_p`, and `top_k`". The migration guide says the same, so what the docs said in October still holds. | Sends none of them. |
| Effort | Haiku 5.5 supports all five levels and `medium` is the default. | Doesn't send it. Reading every line is a job where accuracy matters, so the default is the right one, and the cost difference at Haiku's prices is a fraction of a cent. |
| Thinking | Adaptive thinking is on by default, and its tokens count toward `max_tokens`. | Leaves it on and allows 16,000 tokens, so a long receipt can't run out after thinking. |
| Refusals | Haiku 5.5 "has no server-side fallback". A refusal is `stop_reason: "refusal"` with a 200 status, and its output might not match the schema. | Sends no `fallbacks`. Checks `stop_reason` before parsing and treats a refusal as a failed read. |
| Running out of tokens | `stop_reason: "max_tokens"`: "The output might be incomplete and not match your schema." | Treats it as a failed read. |
| Other restrictions | Prefill returns a 400 on Haiku 5.5. Citations can't be combined with `output_config.format`. | Uses neither. |
| Price | $0.10 per million input tokens and $0.50 per million output tokens, for prompts up to 100,000 tokens. | A worst-case image is 4,784 tokens, about $0.0005. I estimate about $0.002 for a 40-line receipt. That's calculated from these prices, not measured. |

What this check couldn't settle:

- **The fetch tool returned only the first part of the structured outputs page word for word.** The schema limits, refusal behaviour and citations rule above came through its summary. They agree with the same page as read for the recipe model settings.
- **Nothing in the docs says images and `output_config.format` work together, or that they don't.** The structured outputs page doesn't mention images, and the vision page doesn't mention structured outputs. No real key was used on this branch, so the combination has never been run against the real API. Try it with a real key before relying on it.

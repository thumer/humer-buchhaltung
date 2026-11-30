import type { Befund, MengeStand, Quelle } from "../api/eigenverbrauch.ts";
import { Button, TextButton } from "../ui/Button.tsx";
import { Badge } from "../ui/Feedback.tsx";
import { formatDate } from "../ui/format.ts";
import { Card } from "../ui/Layout.tsx";
import { Befunde } from "./Befunde.tsx";
import { artText, formatKwh, mengeText, mitVorzeichen } from "./texte.ts";

/**
 * One quantity with its sources side by side: the chosen one counts, the others show how far they are
 * from it. Choosing is one click (or Enter on the button); a source opens for changing it.
 */
export function MengeKarte({
  stand,
  befunde,
  gesperrt,
  busy,
  onWaehlen,
  onOeffnen,
  onNeu,
}: {
  stand: MengeStand;
  befunde: readonly Befund[];
  gesperrt: boolean;
  busy: boolean;
  onWaehlen: (quelle: Quelle) => void;
  onOeffnen: (quelle: Quelle) => void;
  onNeu: () => void;
}) {
  const text = mengeText[stand.menge];
  const titelId = `menge-${stand.menge}`;
  return (
    <Card className="grid content-start gap-4 p-4 sm:p-5">
      <div>
        <h3 id={titelId} tabIndex={-1} className="outline-none">
          {text.titel}
        </h3>
        <p className="mt-1 text-sm text-ink-muted">{text.erklaerung}</p>
        <p className="mt-3 text-2xl font-semibold tracking-tight tabular-nums">
          {stand.kwh === null ? (
            <span className="text-ink-muted">–</span>
          ) : (
            formatKwh(stand.kwh)
          )}
        </p>
        {stand.kwh === null ? (
          <p className="text-sm text-ink-muted">
            {stand.quellen.length === 0
              ? "Noch keine Quelle."
              : "Bitte eine Quelle wählen."}
          </p>
        ) : null}
      </div>

      {stand.quellen.length > 0 ? (
        <ul className="grid gap-2" aria-labelledby={titelId}>
          {stand.quellen.map((quelle) => (
            <li
              key={quelle.id}
              className="grid grid-cols-[minmax(0,1fr)_auto] items-start gap-x-3 gap-y-1 rounded-control border border-line px-3 py-2.5"
            >
              <div className="min-w-0">
                {gesperrt ? (
                  <span className="font-medium">{artText[quelle.art]}</span>
                ) : (
                  <TextButton
                    onClick={() => onOeffnen(quelle)}
                    className="text-left font-medium"
                  >
                    {artText[quelle.art]}
                    <span className="sr-only"> ändern</span>
                  </TextButton>
                )}
                <p className="text-sm text-ink-muted">
                  <span className="tabular-nums text-ink">
                    {formatKwh(quelle.kwh)}
                  </span>
                  {quelle.differenzKwh !== null ? (
                    <span className="tabular-nums">
                      {" · "}
                      {mitVorzeichen(quelle.differenzKwh, "kWh")}
                      {quelle.differenzProzent !== null
                        ? ` (${mitVorzeichen(quelle.differenzProzent, "%")})`
                        : ""}
                    </span>
                  ) : null}
                </p>
                {quelle.zaehlerstandBeginn !== null &&
                quelle.zaehlerstandEnde !== null ? (
                  <p className="text-sm text-ink-muted tabular-nums">
                    Zählerstand {formatKwh(quelle.zaehlerstandBeginn)} →{" "}
                    {formatKwh(quelle.zaehlerstandEnde)}
                  </p>
                ) : null}
                {quelle.von || quelle.bis || quelle.note ? (
                  <p className="text-sm text-ink-muted">
                    {[
                      quelle.von && quelle.bis
                        ? `${formatDate(quelle.von)} – ${formatDate(quelle.bis)}`
                        : null,
                      quelle.note,
                    ]
                      .filter(Boolean)
                      .join(" · ")}
                  </p>
                ) : null}
              </div>
              <div className="pt-0.5">
                {quelle.gewaehlt ? (
                  <Badge tone="accent">
                    gilt
                    <span className="sr-only">
                      {" "}
                      für {mengeText[stand.menge].titel}
                    </span>
                  </Badge>
                ) : gesperrt ? null : (
                  <Button
                    size="sm"
                    onClick={() => onWaehlen(quelle)}
                    disabled={busy}
                  >
                    Wählen
                    <span className="sr-only">
                      : {artText[quelle.art]} für {mengeText[stand.menge].titel}
                    </span>
                  </Button>
                )}
              </div>
            </li>
          ))}
        </ul>
      ) : null}

      <Befunde befunde={befunde} />

      {gesperrt ? null : (
        <div>
          <TextButton onClick={onNeu}>
            {stand.quellen.length === 0
              ? "Quelle eintragen"
              : "Weitere Quelle eintragen"}
          </TextButton>
        </div>
      )}
    </Card>
  );
}

// Zecimalele vin din API ca text (NET-25, UI-05). Compilatorul nu refuză adunarea, comparația și egalitatea între două texte, deși
// rezultatul e greșit: '100.50' + '200.25' lipește textele, iar '9' > '10' e adevărat. Verificarea caută aceste folosiri pe câmpurile
// marcate `Format: decimal` în src/api/schema.d.ts (și pe variabilele locale inițializate din ele) și eșuează dacă găsește vreuna.
// Reparația: sumele în lei se adună cu sumAmounts (format/money), restul se citește cu Number(...) înaintea operației.
// Găsește și aritmetica pe valoarea trecută prin Number(...) (R10): calculul cu număr binar poate diferi de cel salvat. Adunările și
// scăderile se fac exact cu ajutoarele din format/money; înmulțirile, procentele și rotunjirile vin de la server (câmp sau previzualizare).
// Limită: o valoare trecută printr-o funcție sau printr-un obiect nou nu mai e recunoscută ca zecimală; de aceea `text + text` între câmpuri sau
// variabile, fără niciun text literal, e refuzat oriunde (textele se lipesc cu un șablon `${a}${b}`). Rulare: npm run check:decimal.
import path from 'node:path';
import process from 'node:process';
import ts from 'typescript';

const root = process.cwd();
const configPath = path.join(root, 'tsconfig.app.json');
const config = ts.getParsedCommandLineOfConfigFile(
  configPath,
  {},
  {
    ...ts.sys,
    onUnRecoverableConfigFileDiagnostic: (d) => {
      throw new Error(ts.flattenDiagnosticMessageText(d.messageText, '\n'));
    },
  },
);
const program = ts.createProgram(config.fileNames, config.options);
const checker = program.getTypeChecker();
const K = ts.SyntaxKind;

const strip = (node) => {
  let n = node;
  while (ts.isParenthesizedExpression(n) || ts.isNonNullExpression(n) || ts.isAsExpression(n) || ts.isSatisfiesExpression(n)) n = n.expression;
  return n;
};

/** `anyText`: orice câmp al contractului. Finanțele și o parte din Stocuri își scriu zecimalele ca text simplu, fără marcajul de format. */
const fromSchema = (symbol, anyText = false) =>
  (symbol?.declarations ?? []).some(
    (d) =>
      d.getSourceFile().fileName.endsWith('schema.d.ts') &&
      ((anyText && ts.isPropertySignature(d) && /\bstring\b/.test(d.type?.getText() ?? '')) ||
        /Format: decimal/.test(
          ts
            .getJSDocCommentsAndTags(d)
            .map((j) => j.getText())
            .join(' '),
        )),
  );

/** Expresia este un câmp zecimal din contract sau o variabilă locală inițializată dintr-unul (direct, prin `??`/`?:` sau prin destructurare). */
function isDecimal(expression, depth = 0, anyText = false) {
  const node = strip(expression);
  if (depth > 4) return false;
  if (ts.isPropertyAccessExpression(node)) return fromSchema(checker.getSymbolAtLocation(node.name), anyText);
  if (ts.isBinaryExpression(node) && (node.operatorToken.kind === K.QuestionQuestionToken || node.operatorToken.kind === K.BarBarToken)) {
    return isDecimal(node.left, depth + 1, anyText) || isDecimal(node.right, depth + 1, anyText);
  }
  if (ts.isConditionalExpression(node)) return isDecimal(node.whenTrue, depth + 1, anyText) || isDecimal(node.whenFalse, depth + 1, anyText);
  if (!ts.isIdentifier(node)) return false;
  const symbol = checker.getSymbolAtLocation(node);
  if (fromSchema(symbol, anyText)) return true;
  const declaration = symbol?.valueDeclaration;
  if (declaration === undefined) return false;
  if (ts.isVariableDeclaration(declaration) && ts.isIdentifier(declaration.name)) {
    const constant = (ts.getCombinedNodeFlags(declaration) & ts.NodeFlags.Const) !== 0;
    return constant && declaration.initializer !== undefined && isDecimal(declaration.initializer, depth + 1, anyText);
  }
  if (ts.isBindingElement(declaration) && ts.isObjectBindingPattern(declaration.parent)) {
    const name = declaration.propertyName ?? declaration.name;
    return ts.isIdentifier(name) && fromSchema(checker.getTypeAtLocation(declaration.parent).getProperty(name.text), anyText);
  }
  return false;
}

const ARITHMETIC_KIND = 'aritmetică pe Number(zecimal)';
const ARITHMETIC = new Set([
  K.PlusToken,
  K.MinusToken,
  K.AsteriskToken,
  K.SlashToken,
  K.PercentToken,
  K.PlusEqualsToken,
  K.MinusEqualsToken,
  K.AsteriskEqualsToken,
  K.SlashEqualsToken,
]);

// Modulele trecute deja pe calculul de pe server (R10); lista crește cu fiecare modul, apoi dispare.
const ARITHMETIC_CHECKED = /\/src\/(sales|inventory|finance|purchasing|format)\//;

/** Number(câmp zecimal), direct sau printr-o constantă locală, `??`/`?:` ori Math.abs/round/max/min. */
function isNumericDecimal(expression, depth = 0) {
  const node = strip(expression);
  if (depth > 4) return false;
  if (ts.isCallExpression(node)) {
    const callee = node.expression.getText();
    if (callee === 'Number' || callee === 'parseFloat') return node.arguments.some((a) => isDecimal(a, 0, true));
    return /^Math\.(abs|round|max|min|floor|ceil)$/.test(callee) && node.arguments.some((a) => isNumericDecimal(a, depth + 1));
  }
  if (ts.isPrefixUnaryExpression(node)) return isNumericDecimal(node.operand, depth + 1);
  if (ts.isConditionalExpression(node)) return isNumericDecimal(node.whenTrue, depth + 1) || isNumericDecimal(node.whenFalse, depth + 1);
  if (ts.isBinaryExpression(node) && (node.operatorToken.kind === K.QuestionQuestionToken || node.operatorToken.kind === K.BarBarToken)) {
    return isNumericDecimal(node.left, depth + 1) || isNumericDecimal(node.right, depth + 1);
  }
  if (!ts.isIdentifier(node)) return false;
  const declaration = checker.getSymbolAtLocation(node)?.valueDeclaration;
  return (
    declaration !== undefined &&
    ts.isVariableDeclaration(declaration) &&
    ts.isIdentifier(declaration.name) &&
    (ts.getCombinedNodeFlags(declaration) & ts.NodeFlags.Const) !== 0 &&
    declaration.initializer !== undefined &&
    isNumericDecimal(declaration.initializer, depth + 1)
  );
}

const isNullish = (node) => {
  const n = strip(node);
  return n.kind === K.NullKeyword || (ts.isIdentifier(n) && n.text === 'undefined');
};
const isText = (node) => {
  const n = strip(node);
  return ts.isStringLiteralLike(n) || ts.isTemplateExpression(n);
};

/** Lantul de adunari contine un text literal, deci e o lipire voita. */
const hasText = (node) => {
  const n = strip(node);
  return isText(n) || (ts.isBinaryExpression(n) && n.operatorToken.kind === K.PlusToken && (hasText(n.left) || hasText(n.right)));
};
const isStringType = (node) => (checker.getNonNullableType(checker.getTypeAtLocation(node)).flags & ts.TypeFlags.StringLike) !== 0;
const MONEY_HELPER = /^(\w+(Decimal|Decimals|Amount|Amounts)|decimalOf|decimalText)$/;
/** Text care poate fi o suma: camp, variabila sau rezultatul unui ajutor din format/money; alte apeluri (traduceri, decupari) sunt lipiri voite. */
const isValueText = (node) => {
  const n = strip(node);
  return isStringType(n) && (!ts.isCallExpression(n) || MONEY_HELPER.test(n.expression.getText()));
};

const RELATIONAL = new Set([K.LessThanToken, K.GreaterThanToken, K.LessThanEqualsToken, K.GreaterThanEqualsToken]);
const EQUALITY = new Set([K.EqualsEqualsEqualsToken, K.ExclamationEqualsEqualsToken, K.EqualsEqualsToken, K.ExclamationEqualsToken]);
const NUMERIC_CALL = /^(Number\.(isFinite|isInteger|isNaN|isSafeInteger)|Math\.\w+|isFinite|isNaN)$/;
const NUMERIC_METHOD = new Set(['toFixed', 'toLocaleString', 'toPrecision']);

const findings = [];
function report(sourceFile, node, kind) {
  if (kind === ARITHMETIC_KIND && !ARITHMETIC_CHECKED.test(sourceFile.fileName.replaceAll('\\', '/'))) return;
  const { line } = sourceFile.getLineAndCharacterOfPosition(node.getStart());
  const file = path.relative(root, sourceFile.fileName).replaceAll('\\', '/');
  findings.push(`${file}:${line + 1} [${kind}] ${node.getText().replace(/\s+/g, ' ').slice(0, 140)}`);
}

function visit(sourceFile, node) {
  if (ts.isBinaryExpression(node)) {
    const op = node.operatorToken.kind;
    const left = isDecimal(node.left);
    const right = isDecimal(node.right);
    if (ARITHMETIC.has(op) && !isText(node.left) && !isText(node.right) && (isNumericDecimal(node.left) || isNumericDecimal(node.right))) {
      report(sourceFile, node, ARITHMETIC_KIND);
    }
    if (RELATIONAL.has(op) && (left || right)) report(sourceFile, node, 'comparație între texte');
    else if (op === K.PlusToken && (left || right) && !isText(node.left) && !isText(node.right)) report(sourceFile, node, 'adunare care lipește texte');
    else if (op === K.PlusEqualsToken && right) report(sourceFile, node, 'adunare care lipește texte');
    else if ((op === K.PlusToken || op === K.PlusEqualsToken) && !hasText(node) && !hasText(node.right) && isValueText(node.left) && isValueText(node.right)) {
      report(sourceFile, node, 'adunare care lipește texte');
    } else if (EQUALITY.has(op) && (left || right) && !isNullish(node.left) && !isNullish(node.right) && !isText(node.left) && !isText(node.right)) {
      report(sourceFile, node, 'egalitate între texte');
    } else if ((op === K.AmpersandAmpersandToken || op === K.BarBarToken) && left) report(sourceFile, node, "test de adevăr ('0' e adevărat)");
  } else if (ts.isPrefixUnaryExpression(node) && node.operator === K.MinusToken && isNumericDecimal(node.operand)) {
    report(sourceFile, node, ARITHMETIC_KIND);
  } else if (ts.isPrefixUnaryExpression(node) && node.operator === K.ExclamationToken && isDecimal(node.operand)) {
    report(sourceFile, node, "test de adevăr ('0' e adevărat)");
  } else if ((ts.isIfStatement(node) && isDecimal(node.expression)) || (ts.isConditionalExpression(node) && isDecimal(node.condition))) {
    report(sourceFile, ts.isIfStatement(node) ? node.expression : node, "test de adevăr ('0' e adevărat)");
  } else if (ts.isCallExpression(node)) {
    const callee = node.expression;
    if (NUMERIC_CALL.test(callee.getText()) && node.arguments.some((a) => isDecimal(a))) report(sourceFile, node, 'funcție numerică pe text');
    else if (ts.isPropertyAccessExpression(callee) && NUMERIC_METHOD.has(callee.name.text) && isDecimal(callee.expression)) {
      report(sourceFile, node, 'metodă numerică pe text');
    }
  }
  ts.forEachChild(node, (child) => visit(sourceFile, child));
}

for (const sourceFile of program.getSourceFiles()) {
  const name = sourceFile.fileName.replaceAll('\\', '/');
  if (sourceFile.isDeclarationFile || !name.includes('/src/') || /\.test\.tsx?$/.test(name)) continue;
  visit(sourceFile, sourceFile);
}

if (findings.length > 0) {
  console.error(findings.join('\n'));
  console.error(
    `\ncheck-decimal-text: ${findings.length} folosiri greșite ale zecimalelor text (UI-05). Adunați și scădeți cu ajutoarele din format/money; înmulțirile și procentele le calculează serverul.`,
  );
  process.exit(1);
}
console.log('check-decimal-text: în regulă.');

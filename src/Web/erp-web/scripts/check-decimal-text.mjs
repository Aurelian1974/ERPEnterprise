// Zecimalele vin din API ca text (NET-25, UI-05). Compilatorul nu refuză adunarea, comparația și egalitatea între două texte, deși
// rezultatul e greșit: '100.50' + '200.25' lipește textele, iar '9' > '10' e adevărat. Verificarea caută aceste folosiri pe câmpurile
// marcate `Format: decimal` în src/api/schema.d.ts (și pe variabilele locale inițializate din ele) și eșuează dacă găsește vreuna.
// Reparația: sumele în lei se adună cu sumAmounts (format/money), restul se citește cu Number(...) înaintea operației.
// Limită: o valoare trecută printr-o funcție sau printr-un obiect nou nu mai e recunoscută. Rulare: npm run check:decimal.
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

const fromSchema = (symbol) =>
  (symbol?.declarations ?? []).some(
    (d) =>
      d.getSourceFile().fileName.endsWith('schema.d.ts') &&
      /Format: decimal/.test(
        ts
          .getJSDocCommentsAndTags(d)
          .map((j) => j.getText())
          .join(' '),
      ),
  );

/** Expresia este un câmp zecimal din contract sau o variabilă locală inițializată dintr-unul (direct, prin `??`/`?:` sau prin destructurare). */
function isDecimal(expression, depth = 0) {
  const node = strip(expression);
  if (depth > 4) return false;
  if (ts.isPropertyAccessExpression(node)) return fromSchema(checker.getSymbolAtLocation(node.name));
  if (ts.isBinaryExpression(node) && (node.operatorToken.kind === K.QuestionQuestionToken || node.operatorToken.kind === K.BarBarToken)) {
    return isDecimal(node.left, depth + 1) || isDecimal(node.right, depth + 1);
  }
  if (ts.isConditionalExpression(node)) return isDecimal(node.whenTrue, depth + 1) || isDecimal(node.whenFalse, depth + 1);
  if (!ts.isIdentifier(node)) return false;
  const symbol = checker.getSymbolAtLocation(node);
  if (fromSchema(symbol)) return true;
  const declaration = symbol?.valueDeclaration;
  if (declaration === undefined) return false;
  if (ts.isVariableDeclaration(declaration) && ts.isIdentifier(declaration.name)) {
    const constant = (ts.getCombinedNodeFlags(declaration) & ts.NodeFlags.Const) !== 0;
    return constant && declaration.initializer !== undefined && isDecimal(declaration.initializer, depth + 1);
  }
  if (ts.isBindingElement(declaration) && ts.isObjectBindingPattern(declaration.parent)) {
    const name = declaration.propertyName ?? declaration.name;
    return ts.isIdentifier(name) && fromSchema(checker.getTypeAtLocation(declaration.parent).getProperty(name.text));
  }
  return false;
}

const isNullish = (node) => {
  const n = strip(node);
  return n.kind === K.NullKeyword || (ts.isIdentifier(n) && n.text === 'undefined');
};
const isText = (node) => {
  const n = strip(node);
  return ts.isStringLiteralLike(n) || ts.isTemplateExpression(n);
};

const RELATIONAL = new Set([K.LessThanToken, K.GreaterThanToken, K.LessThanEqualsToken, K.GreaterThanEqualsToken]);
const EQUALITY = new Set([K.EqualsEqualsEqualsToken, K.ExclamationEqualsEqualsToken, K.EqualsEqualsToken, K.ExclamationEqualsToken]);
const NUMERIC_CALL = /^(Number\.(isFinite|isInteger|isNaN|isSafeInteger)|Math\.\w+|isFinite|isNaN)$/;
const NUMERIC_METHOD = new Set(['toFixed', 'toLocaleString', 'toPrecision']);

const findings = [];
function report(sourceFile, node, kind) {
  const { line } = sourceFile.getLineAndCharacterOfPosition(node.getStart());
  const file = path.relative(root, sourceFile.fileName).replaceAll('\\', '/');
  findings.push(`${file}:${line + 1} [${kind}] ${node.getText().replace(/\s+/g, ' ').slice(0, 140)}`);
}

function visit(sourceFile, node) {
  if (ts.isBinaryExpression(node)) {
    const op = node.operatorToken.kind;
    const left = isDecimal(node.left);
    const right = isDecimal(node.right);
    if (RELATIONAL.has(op) && (left || right)) report(sourceFile, node, 'comparație între texte');
    else if (op === K.PlusToken && (left || right) && !isText(node.left) && !isText(node.right)) report(sourceFile, node, 'adunare care lipește texte');
    else if (op === K.PlusEqualsToken && right) report(sourceFile, node, 'adunare care lipește texte');
    else if (EQUALITY.has(op) && (left || right) && !isNullish(node.left) && !isNullish(node.right) && !isText(node.left) && !isText(node.right)) {
      report(sourceFile, node, 'egalitate între texte');
    } else if ((op === K.AmpersandAmpersandToken || op === K.BarBarToken) && left) report(sourceFile, node, "test de adevăr ('0' e adevărat)");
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
  console.error(`\ncheck-decimal-text: ${findings.length} folosiri greșite ale zecimalelor text (UI-05). Adunați cu sumAmounts sau citiți cu Number(...).`);
  process.exit(1);
}
console.log('check-decimal-text: în regulă.');

import java.io.IOException;
import java.io.UncheckedIOException;
import java.net.URL;
import java.net.URLClassLoader;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.Comparator;
import java.util.Enumeration;
import java.util.HexFormat;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import java.util.stream.Collectors;
import java.util.stream.Stream;

public class Check {
    static final String SHA256 = "936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88";
    static final String TOOLS = "http:tla2tools[url=https://github.com/tlaplus/tlaplus/releases/download/v1.7.4/tla2tools.jar,"
        + "checksum=sha256:" + SHA256 + "]@1.7.4";
    static final Path SPECS = Path.of("specs");
    static Path jar;

    record Run(String spec, String protocol, String invariant, Path trace) {
        Run(String spec, String protocol, String invariant) {
            this(spec, protocol, invariant, null);
        }

        String name() {
            return trace == null ? spec + "/" + protocol : spec + "/trace/" + scenario(trace);
        }
    }

    record Result(Run run, boolean ok, String summary, String output) { }

    public static void main(String[] args) throws Exception {
        if (!Files.isDirectory(SPECS)) {
            throw new IllegalStateException("Run from the repository root: java specs/Check.java [Spec...]");
        }
        jar = tools().toAbsolutePath();

        var specs = args.length > 0 ? List.of(args) : listSpecs();
        var runs = new ArrayList<Run>();
        var problems = new ArrayList<String>();
        for (var spec : specs) {
            runs.addAll(plan(spec, problems));
        }

        var results = runs.parallelStream().map(Check::check).collect(Collectors.toList());
        for (var result : results) {
            System.out.println((result.ok() ? "ok    " : "FAIL  ") + result.run().name() + ": " + result.summary());
            if (!result.ok()) {
                System.out.println(result.output());
                problems.add(result.run().name() + ": " + result.summary());
            }
        }

        problems.forEach(problem -> System.err.println("error: " + problem));
        System.exit(problems.isEmpty() ? 0 : 1);
    }

    static List<String> listSpecs() throws IOException {
        try (var dirs = Files.list(SPECS)) {
            return dirs.filter(dir -> Files.exists(dir.resolve(dir.getFileName() + ".tla")))
                .map(dir -> dir.getFileName().toString()).sorted().collect(Collectors.toList());
        }
    }

    static List<Run> plan(String spec, List<String> problems) throws IOException, ReflectiveOperationException {
        var tla = Files.readString(SPECS.resolve(spec).resolve(spec + ".tla"));
        var configPath = SPECS.resolve(spec).resolve(spec + ".cfg");
        var cfg = Files.readString(configPath);

        var mutations = new LinkedHashMap<String, String>();
        var record = Pattern.compile("^Mutations == \\[(.*?)^\\]", Pattern.MULTILINE | Pattern.DOTALL).matcher(tla);
        if (record.find()) {
            var entry = Pattern.compile("(\\w+)\\s*\\|->\\s*\"(\\w+)\"").matcher(record.group(1));
            while (entry.find()) {
                mutations.put(entry.group(1), entry.group(2));
            }
        }

        for (var invariant : invariants(configPath)) {
            if (!invariant.equals("TypeOK") && !mutations.containsValue(invariant)) {
                problems.add(spec + ": no mutation in Mutations violates " + invariant
                    + "; add one that reorders or drops a real step, or the invariant checks nothing.");
            }
        }

        var runs = new ArrayList<Run>();
        runs.add(new Run(spec, protocolOf(cfg), null));
        mutations.forEach((protocol, invariant) -> runs.add(new Run(spec, protocol, invariant)));

        var traces = traces(spec);
        var traceSpec = Files.exists(SPECS.resolve(spec).resolve(spec + "Trace.tla"));
        if (!traces.isEmpty() && !traceSpec) {
            problems.add(spec + ": traces/ needs " + spec + "Trace.tla to map each event to an action.");
        } else if (traceSpec && traces.isEmpty()) {
            problems.add(spec + ": " + spec + "Trace.tla replays nothing; add traces/<scenario>.trace recorded by a test.");
        }
        traces.forEach(trace -> runs.add(new Run(spec, protocolOf(cfg), null, trace)));
        return runs;
    }

    static List<Path> traces(String spec) throws IOException {
        var directory = SPECS.resolve(spec).resolve("traces");
        if (!Files.isDirectory(directory)) {
            return List.of();
        }
        try (var files = Files.list(directory)) {
            return files.filter(file -> file.toString().endsWith(".trace")).sorted().collect(Collectors.toList());
        }
    }

    static String scenario(Path trace) {
        var name = trace.getFileName().toString();
        return name.substring(0, name.length() - ".trace".length());
    }

    static List<String> events(Path trace) throws IOException {
        return Files.readAllLines(trace, StandardCharsets.UTF_8).stream()
            .map(String::trim).filter(line -> !line.isEmpty()).collect(Collectors.toList());
    }

    static String traceData(List<String> events) {
        var tuples = events.stream().map(event -> Arrays.stream(event.split("\\s+"))
                .map(token -> {
                    if (!token.matches("\\w+")) {
                        throw new IllegalArgumentException("Trace tokens are words: " + event);
                    }
                    return token.equals("TRUE") || token.equals("FALSE") ? token : "\"" + token + "\"";
                })
                .collect(Collectors.joining(", ", "<<", ">>")))
            .collect(Collectors.joining(",\n    ", "<<\n    ", "\n>>"));
        return "---- MODULE TraceData ----\nTrace == " + tuples + "\n====\n";
    }

    // The source-file launcher starts before the tools jar is on its classpath.
    static List<?> invariants(Path configPath) throws IOException, ReflectiveOperationException {
        try (var tools = new URLClassLoader(new URL[] { jar.toUri().toURL() })) {
            var configType = tools.loadClass("tlc2.tool.impl.ModelConfig");
            var config = configType.getConstructor(String.class, tools.loadClass("util.FilenameToStream"))
                .newInstance(configPath.toAbsolutePath().toString(), null);
            configType.getMethod("parse").invoke(config);
            var names = configType.getMethod("getInvariants").invoke(config);
            return Collections.list((Enumeration<?>) names.getClass().getMethod("elements").invoke(names));
        }
    }

    static String protocolOf(String cfg) {
        Matcher protocol = Pattern.compile("^CONSTANT Protocol = \"(\\w+)\"$", Pattern.MULTILINE).matcher(cfg);
        if (!protocol.find()) {
            throw new IllegalStateException("A spec's .cfg must set CONSTANT Protocol = \"<passing protocol>\".");
        }
        return protocol.group(1);
    }

    static Result check(Run run) {
        Path work = null;
        try {
            work = Files.createTempDirectory("kiji-" + run.spec() + "-");
            var source = SPECS.resolve(run.spec());
            Files.copy(source.resolve(run.spec() + ".tla"), work.resolve(run.spec() + ".tla"));
            var cfg = Files.readString(source.resolve(run.spec() + ".cfg"))
                .replaceFirst("(?m)^CONSTANT Protocol = \"\\w+\"$", "CONSTANT Protocol = \"" + run.protocol() + "\"");
            var module = run.spec();
            List<String> events = List.of();
            if (run.trace() != null) {
                module = run.spec() + "Trace";
                events = events(run.trace());
                Files.copy(source.resolve(module + ".tla"), work.resolve(module + ".tla"));
                Files.writeString(work.resolve("TraceData.tla"), traceData(events));
                cfg = cfg.replaceFirst("(?m)^INIT Init$", "INIT TraceInit").replaceFirst("(?m)^NEXT Next$", "NEXT TraceNext")
                    + "\nINVARIANT Unconsumed\n";
            }
            Files.writeString(work.resolve(module + ".cfg"), cfg);

            var java = ProcessHandle.current().info().command().orElse("java");
            var process = new ProcessBuilder(java, "-XX:+UseParallelGC", "-cp", jar.toString(),
                    "tlc2.TLC", "-workers", "1", "-fp", "0", "-metadir", work.resolve("states").toString(),
                    "-config", module + ".cfg", module + ".tla")
                .directory(work.toFile()).redirectErrorStream(true).start();
            var output = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8);
            var code = process.waitFor();
            var lines = Arrays.asList(output.split("\\R"));

            if (run.trace() != null) {
                if (code == 12 && lines.contains("Error: Invariant Unconsumed is violated.")) {
                    return new Result(run, true, "accepts all " + events.size() + " events", output);
                }
                var matched = Pattern.compile("^/\\\\ consumed = (\\d+)$", Pattern.MULTILINE).matcher(output).results()
                    .mapToInt(match -> Integer.parseInt(match.group(1))).max();
                return code == 11 && matched.isPresent() && matched.getAsInt() < events.size()
                    ? new Result(run, false, "rejects event " + (matched.getAsInt() + 1) + " (" + events.get(matched.getAsInt())
                        + "): no action of the model matches it", output)
                    : new Result(run, false, "expected every event to match, TLC exited " + code, output);
            }
            if (run.invariant() == null) {
                var states = lines.stream().filter(line -> line.contains("distinct states found")).findFirst().orElse("");
                return code == 0 && lines.contains("Model checking completed. No error has been found.")
                    ? new Result(run, true, "passes (" + states.trim() + ")", output)
                    : new Result(run, false, "expected no violation, TLC exited " + code, output);
            }
            return code == 12 && lines.contains("Error: Invariant " + run.invariant() + " is violated.")
                ? new Result(run, true, "violates " + run.invariant() + " as required", output)
                : new Result(run, false, "expected a violation of " + run.invariant() + ", TLC exited " + code, output);
        } catch (IOException exception) {
            throw new UncheckedIOException(exception);
        } catch (InterruptedException exception) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException(exception);
        } finally {
            delete(work);
        }
    }

    static Path tools() throws IOException, InterruptedException, NoSuchAlgorithmException {
        var configured = System.getenv("TLA2TOOLS");
        if (configured != null && !configured.isEmpty()) {
            var path = Path.of(configured);
            var digest = MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(path));
            if (!SHA256.equals(HexFormat.of().formatHex(digest))) {
                throw new IOException("TLA2TOOLS SHA-256 mismatch for " + path + "; expected " + SHA256);
            }
            return path;
        }
        var where = mise("where", TOOLS);
        if (where == null) {
            mise("install", TOOLS);
            where = mise("where", TOOLS);
        }
        if (where == null) {
            throw new IllegalStateException("Cannot find tla2tools.jar: install mise, or set TLA2TOOLS to the jar's path.");
        }
        return Path.of(where, "tla2tools.jar");
    }

    static String mise(String... args) throws IOException, InterruptedException {
        var command = new ArrayList<String>(List.of("mise"));
        command.addAll(List.of(args));
        Process process;
        try {
            process = new ProcessBuilder(command).redirectError(ProcessBuilder.Redirect.INHERIT).start();
        } catch (IOException exception) {
            return null;
        }
        var output = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8).trim();
        return process.waitFor() == 0 && !output.isEmpty() ? output : null;
    }

    static void delete(Path directory) {
        if (directory == null) {
            return;
        }
        try (Stream<Path> paths = Files.walk(directory)) {
            for (var path : paths.sorted(Comparator.reverseOrder()).collect(Collectors.toList())) {
                Files.deleteIfExists(path);
            }
        } catch (IOException exception) {
            throw new UncheckedIOException(exception);
        }
    }
}
